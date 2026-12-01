#!/usr/bin/env dotnet
#:package Azure.AI.Projects
#:package Azure.Identity
#:package OpenAI
#:package System.CommandLine
#:package YamlDotNet
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _common/JsonLines.cs
#:include _common/Foundry.cs
#:include _lib/PyYaml.cs
#:include _lib/VersionLabels.cs
#:include _lib/ScoreRounds.cs

// Scores one pinned agent version on the testing questions with the locked scorecard (step 07 run). A port of
// score_version.py plus the round bookkeeping scripts/07-score.sh did with jq. Each round creates a Foundry evaluation
// and one run that sends every testing question to the agent at exactly --version, scores each answer with the
// scorecard named in src/agent/eval.yaml, and waits for the run. Billable.
//
//   dotnet run --file src/scripts/score-version.cs -- --label v3 --version 3 [--repeats 3]
//   dotnet run --file src/scripts/score-version.cs -- --version 3 --name <eval and run name>
//
// With --label, rounds are named ct-<label>-<stamp>-r<N> (N counts on from the label's rounds in runs.jsonl), and each
// round writes .azure/<environment>/scores/<name>.log (its progress) and <name>.log.json ({"eval_id", "run_id",
// "report_url"}) and appends {"label", "version", "eval_id", "run_id", "name"} to runs.jsonl, the file step 07 compare
// reads. With --name, one round runs under that name and nothing is recorded (score_version.py's interface).
// stdout: one JSON line, {"label", "version", "runs": [{"name", "eval_id", "run_id", "report_url"}]} with --label, or
// {"eval_id", "run_id", "report_url"} with --name. Progress goes to stderr. Exit codes: 0 scored, 1 a run failed or did
// not finish in time (read the round's .log), 2 bad arguments or unknown label, 130 Ctrl+C.
#pragma warning disable OPENAI001 // EvaluationClient is experimental in OpenAI 2.x.

using System.ClientModel;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using OpenAI.Evals;

var versionOption = new Option<string>("--version") { Description = "Agent version to pin.", HelpName = "number", Required = true };
var labelOption = new Option<string?>("--label") { Description = "Version label (v1, v2, ..., v3-tools-student); records each round in runs.jsonl.", HelpName = "label" };
var repeatsOption = new Option<int>("--repeats") { Description = "Rounds to score with --label.", HelpName = "n", DefaultValueFactory = _ => 1 };
var nameOption = new Option<string?>("--name") { Description = "Evaluation and run name of one unrecorded round (instead of --label).", HelpName = "name" };
var pollOption = new Option<int>("--poll-seconds") { Description = "Seconds between run status checks.", HelpName = "seconds", DefaultValueFactory = _ => 15 };
var timeoutOption = new Option<int>("--timeout-minutes") { Description = "Minutes to wait for one run.", HelpName = "minutes", DefaultValueFactory = _ => 60 };
var command = new RootCommand(
    "Score one pinned agent version on the testing questions with the locked scorecard. --label records each round in "
    + ".azure/<environment>/scores/runs.jsonl for step 07 compare; --name runs one unrecorded round. Billable.");
foreach (var builtIn in command.Options.OfType<VersionOption>().ToList())
{
    command.Options.Remove(builtIn); // --version is the agent version here.
}

foreach (var option in (Option[])[versionOption, labelOption, repeatsOption, nameOption, pollOption, timeoutOption])
{
    command.Options.Add(option);
}

command.Validators.Add(result =>
{
    var label = result.GetValue(labelOption);
    var name = result.GetValue(nameOption);
    if ((label is null) == (name is null))
    {
        result.AddError("Pass --label to record the rounds, or --name for one unrecorded round.");
    }
    else if (name is not null && result.GetResult(repeatsOption) is { Implicit: false })
    {
        result.AddError("--repeats needs --label.");
    }
});
command.SetAction((parseResult, cancellationToken) => Score.RunAsync(
    parseResult.GetValue(versionOption)!,
    parseResult.GetValue(labelOption),
    parseResult.GetValue(repeatsOption),
    parseResult.GetValue(nameOption),
    parseResult.GetValue(pollOption),
    parseResult.GetValue(timeoutOption),
    cancellationToken));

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

internal static class Score
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> RunAsync(string version, string? label, int repeats, string? name, int pollSeconds, int timeoutMinutes, CancellationToken cancellationToken)
    {
        if (label is not null)
        {
            VersionLabels.Key(label);
            if (repeats < 1)
            {
                throw new ScriptException("--repeats must be at least 1", exitCode: 2);
            }
        }

        var root = RepositoryPaths.FindRoot();
        var configPath = Path.Combine(root, "src", "agent", "eval.yaml");
        var settings = ScoreRounds.ReadSettings(PyYaml.Load(File.ReadAllText(configPath)), Path.GetDirectoryName(configPath)!);
        var rows = ScoreRounds.SelectRows(JsonLines.Read(settings.DatasetPath), settings.MaxSamples);
        var endpoint = Foundry.Endpoint() ?? throw new ScriptException("Select the session azd environment first.");
        var project = Foundry.CreateProjectClient(endpoint);
        var evaluations = project.ProjectOpenAIClient.GetEvaluationClient();
        string judgeParameter;
        try
        {
            judgeParameter = ScoreRounds.JudgeParameter(Foundry.Object(await project.Evaluators.GetVersionAsync(
                settings.EvaluatorName, settings.EvaluatorVersion, Foundry.Options(cancellationToken))));
        }
        catch (ClientResultException ex) when (ex.Status == 404)
        {
            throw new ScriptException($"Scorecard {settings.EvaluatorName} v{settings.EvaluatorVersion} does not exist in this project. Register it first: scripts/06-scorecard");
        }

        if (label is null)
        {
            var single = await ScoreOnceAsync(evaluations, name!, version, settings, judgeParameter, rows, pollSeconds, timeoutMinutes, log: null, cancellationToken);
            ConsoleOutput.Result(Round(single, includeName: false));
            return 0;
        }

        var environment = AzdEnv.Current.TryGet("AZURE_ENV_NAME") ?? throw new ScriptException("Select the session azd environment first.");
        var scores = Path.Combine(root, ".azure", environment, "scores");
        Directory.CreateDirectory(scores);
        var runsFile = Path.Combine(scores, "runs.jsonl");
        var previous = File.Exists(runsFile) ? ScoreRounds.PreviousRounds(JsonLines.Read(runsFile), label) : 0;
        var startedAt = DateTimeOffset.UtcNow;
        var rounds = new JsonArray();
        for (var round = 1; round <= repeats; round++)
        {
            var number = previous + round;
            var roundName = ScoreRounds.RunName(label, startedAt, number);
            var logFile = Path.Combine(scores, roundName + ".log");
            ConsoleOutput.Info($"Scoring {label} (version {version}), round {number} ({round} of {repeats} in this run)...");
            RoundResult result;
            await using (var log = new StreamWriter(logFile, append: false, Utf8) { AutoFlush = true })
            {
                try
                {
                    result = await ScoreOnceAsync(evaluations, roundName, version, settings, judgeParameter, rows, pollSeconds, timeoutMinutes, log, cancellationToken);
                }
                catch (ScriptException ex)
                {
                    await log.WriteLineAsync(ex.Message);
                    throw new ScriptException($"{ex.Message}\nScoring failed; read {Path.GetRelativePath(root, logFile).Replace('\\', '/')}.");
                }
            }

            await File.WriteAllTextAsync(logFile + ".json", ScoreRounds.ResultLine(result.EvalId, result.RunId, result.ReportUrl) + "\n", Utf8, cancellationToken);
            JsonLines.Append(runsFile, ScoreRounds.RunsLine(label, version, result.EvalId, result.RunId, roundName));
            rounds.Add((JsonNode)Round(result, includeName: true));
        }

        ConsoleOutput.Result(new JsonObject { ["label"] = label, ["version"] = version, ["runs"] = rounds });
        return 0;
    }

    // One evaluation and run; progress goes to stderr and, for a recorded round, to its log.
    private static async Task<RoundResult> ScoreOnceAsync(
        EvaluationClient evaluations, string name, string version, EvalSettings settings, string judgeParameter, IReadOnlyList<JsonObject> rows,
        int pollSeconds, int timeoutMinutes, StreamWriter? log, CancellationToken cancellationToken)
    {
        async Task InfoAsync(string message)
        {
            ConsoleOutput.Info(message);
            if (log is not null)
            {
                await log.WriteLineAsync(message);
            }
        }

        JsonObject evaluation;
        JsonObject run;
        try
        {
            evaluation = Foundry.Object(await evaluations.CreateEvaluationAsync(Foundry.Content(ScoreRounds.EvaluationBody(name, settings, rows, judgeParameter)), Foundry.Options(cancellationToken)));
            var evalId = Foundry.Text(evaluation["id"]) ?? throw new ScriptException($"The evaluation has no id: {evaluation.ToJsonString()}");
            run = Foundry.Object(await evaluations.CreateEvaluationRunAsync(evalId, Foundry.Content(ScoreRounds.RunBody(name, settings, rows, version)), Foundry.Options(cancellationToken)));
        }
        catch (ClientResultException ex)
        {
            throw new ScriptException($"Foundry refused the scoring request ({ex.Status}): {ex.Message.Split('\n')[0]}");
        }

        var evaluationId = Foundry.Text(evaluation["id"])!;
        var runId = Foundry.Text(run["id"]) ?? throw new ScriptException($"The run has no id: {run.ToJsonString()}");
        await InfoAsync($"Eval: {evaluationId}\nRun:  {runId}");

        var clock = Stopwatch.StartNew();
        while (!ScoreRounds.IsTerminal(Foundry.Text(run["status"])))
        {
            if (clock.Elapsed > TimeSpan.FromMinutes(timeoutMinutes))
            {
                throw new ScriptException($"Run {runId} did not finish in {timeoutMinutes} minutes.");
            }

            await Task.Delay(TimeSpan.FromSeconds(pollSeconds), cancellationToken);
            run = Foundry.Object(await evaluations.GetEvaluationRunAsync(evaluationId, runId, Foundry.Options(cancellationToken)));
            await InfoAsync(ScoreRounds.StatusLine(run));
        }

        var status = Foundry.Text(run["status"]);
        if (status != "completed")
        {
            throw new ScriptException($"Run {runId} ended with status {status}: {run["error"]?.ToJsonString() ?? "None"}");
        }

        return new RoundResult(name, evaluationId, runId, Foundry.Text(run["report_url"]));
    }

    private static JsonObject Round(RoundResult result, bool includeName)
    {
        var json = new JsonObject();
        if (includeName)
        {
            json["name"] = result.Name;
        }

        json["eval_id"] = result.EvalId;
        json["run_id"] = result.RunId;
        json["report_url"] = result.ReportUrl;
        return json;
    }

    private sealed record RoundResult(string Name, string EvalId, string RunId, string? ReportUrl);
}
