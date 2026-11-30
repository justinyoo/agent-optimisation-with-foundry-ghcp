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

// Compares scored versions using their actual Foundry evaluation results (step 07 compare). A port of
// compare_scores.py: reads the runs recorded in .azure/<environment>/scores/runs.jsonl, downloads each run's output
// items, and builds one comparison table (mean score, change vs v1, pass rate, levels, weakest area, speed, tokens) and
// one table of scorecard dimensions. Read-only against Azure; writes both tables to .azure/<environment>/scores/summary.md.
//
//   dotnet run --file src/scripts/compare-scores.cs
//
// The tables and the notes go to stderr. stdout: one JSON line {"summary", "labels"} (summary.md relative to the
// repository, with /). Exit codes: 0 done, 1 no runs recorded yet or an Azure call failed, 2 bad arguments, 130 Ctrl+C.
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
    + ".azure/<environment>/scores/runs.jsonl, downloads each run's row results, and prints one comparison table. "
    + "Read-only against Azure; writes a private summary under .azure/<environment>/scores/.");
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

        var evaluations = Foundry.CreateProjectClient(endpoint).ProjectOpenAIClient.GetEvaluationClient();
        var rows = new List<ScoreSummary>();
        foreach (var (label, runs) in groups)
        {
            var items = new List<JsonObject>();
            foreach (var run in runs)
            {
                items.AddRange(await OutputItemsAsync(evaluations, Required(run, "eval_id"), Required(run, "run_id"), cancellationToken));
            }

            rows.Add(ScoreComparison.Summarize(label, ScoreComparison.Version(runs), items, levels));
        }

        var output = ScoreComparison.Table(rows) + "\n\n" + ScoreComparison.DimensionTable(rows);
        ConsoleOutput.Info(output);
        ConsoleOutput.Info("\nQuality comes from the locked scorecard; speed and tokens are measured separately.");
        ConsoleOutput.Info("A version is only an improvement if it keeps the policy decisions right. Check the policy dimensions.");
        var summaryFile = Path.Combine(folder, "summary.md");
        File.WriteAllText(summaryFile, output + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ConsoleOutput.Result(new JsonObject
        {
            ["summary"] = Path.GetRelativePath(root, summaryFile).Replace('\\', '/'),
            ["labels"] = new JsonArray([.. rows.Select(row => (JsonNode?)row.Label)]),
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
