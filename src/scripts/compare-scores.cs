#!/usr/bin/env dotnet
#:package Azure.AI.Projects
#:package Azure.Identity
#:package OpenAI
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _common/JsonLines.cs
#:include _common/Foundry.cs
#:include _lib/PyStatistics.cs
#:include _lib/VersionLabels.cs
#:include _lib/ScoreComparison.cs
#:include _lib/LockedScorecard.cs
#:include _lib/Climb.cs

// Compares scored versions using their actual Foundry evaluation results (step 07 compare). Reads the runs recorded in
// .azure/<environment>/scores/runs.jsonl, downloads each run's output items, and builds three tables: one row per
// version (mean score, change vs v1, pass rate, levels, weakest area, speed, tokens), the climb (each version judged
// against the best version so far: the paired difference over the testing questions with a 95% bootstrap interval, the
// policy dimensions of data/scorecard.json, the cost per answer at the prices in data/model-prices.json, and whether it
// became the new best), and the scorecard dimensions. Read-only against Azure; writes the tables and a Mermaid chart to
// .azure/<environment>/scores/summary.md and the chart to climb.svg next to it.
//
//   dotnet run --file src/scripts/compare-scores.cs
//
// The tables and the notes go to stderr. stdout: one JSON line {"summary", "chart", "labels", "best"} (paths relative to
// the repository, with /). Exit codes: 0 done, 1 no runs recorded yet or an Azure call failed, 2 bad arguments, 130
// Ctrl+C.
#pragma warning disable OPENAI001 // EvaluationClient is experimental in OpenAI 2.x.

using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using OpenAI.Evals;

var command = new RootCommand(
    "Compare scored versions using their actual Foundry evaluation results. Reads the runs recorded by step 07 from "
    + ".azure/<environment>/scores/runs.jsonl, downloads each run's row results, and prints the version table, the climb "
    + "(each version against the best so far), and the scorecard dimensions. Read-only against Azure; writes a private "
    + "summary and chart under .azure/<environment>/scores/.");
command.SetAction((_, cancellationToken) => Compare.RunAsync(cancellationToken));

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    // Help and parse errors are for people, so they go to stderr; stdout carries only the result line.
    var parseResult = command.Parse(args);
    if (parseResult.Action is ParseErrorAction)
    {
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    return await parseResult.InvokeAsync(
        new InvocationConfiguration { Output = Console.Error, EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

internal static class Compare
{
    public static async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var root = RepositoryPaths.FindRoot();
        var environment = AzdEnv.Current.TryGet("AZURE_ENV_NAME");
        var endpoint = Foundry.Endpoint();
        if (environment is null || endpoint is null)
        {
            throw new ScriptException("Select the session azd environment first.");
        }

        var folder = Path.Combine(root, ".azure", environment, "scores");
        var runsFile = Path.Combine(folder, "runs.jsonl");
        if (!File.Exists(runsFile))
        {
            throw new ScriptException("No scored runs yet. Run step 07 for v1 first.");
        }

        var groups = ScoreComparison.GroupRuns(JsonLines.Read(runsFile));
        var levels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var question in QuestionSets.LoadSet(root, "testing"))
        {
            levels[question.Id] = question.Level ?? "None";
        }

        var scorecard = LockedScorecard.Load(root);
        var prices = ModelPrices.Load(root);
        var evaluations = Foundry.CreateProjectClient(endpoint).ProjectOpenAIClient.GetEvaluationClient();
        var rows = new List<ScoreSummary>();
        var attempts = new List<Attempt>();
        foreach (var (label, runs) in groups)
        {
            var items = new List<JsonObject>();
            foreach (var run in runs)
            {
                items.AddRange(await OutputItemsAsync(evaluations, Required(run, "eval_id"), Required(run, "run_id"), cancellationToken));
            }

            var version = ScoreComparison.Version(runs);
            rows.Add(ScoreComparison.Summarize(label, version, items, levels));
            attempts.Add(Attempt.From(label, version, items, prices));
        }

        var steps = Climb.Walk(attempts, scorecard.PolicyDimensions);
        var summary = Climb.Summary(steps, attempts);
        var tables = ScoreComparison.Table(rows) + "\n\n" + Climb.Table(steps, prices.Currency) + "\n\n" + ScoreComparison.DimensionTable(rows);
        ConsoleOutput.Info(tables);
        ConsoleOutput.Info("\n" + summary);
        ConsoleOutput.Info("Quality comes from the locked scorecard; speed, tokens, and cost are measured separately.");
        ConsoleOutput.Info("A version is the new best only when it beats the best so far beyond the noise (its whole 95% interval is above zero) and no policy dimension went down.");
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var summaryFile = Path.Combine(folder, "summary.md");
        var chartFile = Path.Combine(folder, "climb.svg");
        File.WriteAllText(summaryFile, tables + "\n\n" + summary + "\n\n" + Climb.Mermaid(steps) + "\n", utf8);
        File.WriteAllText(chartFile, Climb.Svg(steps), utf8);
        ConsoleOutput.Info($"Chart: {Path.GetRelativePath(root, chartFile).Replace('\\', '/')}");
        ConsoleOutput.Result(new JsonObject
        {
            ["summary"] = Path.GetRelativePath(root, summaryFile).Replace('\\', '/'),
            ["chart"] = Path.GetRelativePath(root, chartFile).Replace('\\', '/'),
            ["labels"] = new JsonArray([.. rows.Select(row => (JsonNode?)row.Label)]),
            ["best"] = steps.Count > 0 ? steps[^1].Best : null,
        });
        return 0;
    }

    // Every output item of a run, following has_more and last_id like the OpenAI Python client's auto-paging.
    private static async Task<List<JsonObject>> OutputItemsAsync(EvaluationClient evaluations, string evalId, string runId, CancellationToken cancellationToken)
    {
        var items = new List<JsonObject>();
        string? after = null;
        while (true)
        {
            var page = Foundry.Object(await evaluations.GetEvaluationRunOutputItemsAsync(
                evalId, runId, limit: null, order: null, after: after, outputItemStatus: null, Foundry.Options(cancellationToken)));
            items.AddRange((page["data"] as JsonArray ?? []).OfType<JsonObject>());
            after = Foundry.Text(page["last_id"]);
            if (page["has_more"] is not JsonValue more || more.GetValueKind() != System.Text.Json.JsonValueKind.True || after is null)
            {
                return items;
            }
        }
    }

    private static string Required(JsonObject run, string key) =>
        Foundry.Text(run[key]) ?? throw new ScriptException($"A line of runs.jsonl has no {key}: {run.ToJsonString()}");
}
