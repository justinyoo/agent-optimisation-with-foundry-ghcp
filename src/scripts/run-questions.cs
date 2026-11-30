#!/usr/bin/env dotnet
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _lib/PyStatistics.cs
#:include _lib/QuestionRuns.cs

// Sends a question set to one hosted agent version and records what happened (steps 04 and 09 generate). A port of
// run_questions.py. Each question runs through `azd ai agent invoke --version N --new-session --new-conversation`, so
// it gets a fresh session and conversation pinned to that version and live portal traffic is unaffected. Billable.
//
//   dotnet run --file src/scripts/run-questions.cs -- --set exploring --version 1 --repeats 3 [--parallel 2] [--limit 4]
//
// Writes, under .azure/<environment>/questions/ (the same files and formats as the Python script):
//   <set>-v<version>-<stamp>.jsonl   one line per answer: json.dumps(record, ensure_ascii=False)
//   <set>-v<version>-<stamp>.md      the per-level summary table
//   <set>-v<version>-latest.json     the run window (started_at, finished_at) that step 06 drafts the scorecard from
// stdout: one JSON line {"results", "summary", "window", "questions", "asked", "answered", "errors"} (paths relative to
// the repository, with /). Progress and the summary table go to stderr. Exit codes: 0 done (unanswered questions are
// recorded as errors, as before), 1 bad values or question sets not ready, 2 bad arguments, 4 azd missing, 130 Ctrl+C.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var setOption = new Option<string>("--set") { Description = "Question set to ask.", HelpName = "name", Required = true };
setOption.AcceptOnlyFromAmong([.. QuestionSets.Names]);
var versionOption = new Option<string>("--version") { Description = "Immutable agent version to ask, for example 1.", HelpName = "number", Required = true };
var repeatsOption = new Option<int>("--repeats") { Description = "How many times to ask the whole set.", HelpName = "n", DefaultValueFactory = _ => 1 };
var limitOption = new Option<int?>("--limit") { Description = "Ask only the first N questions (for a quick check).", HelpName = "n" };
var pauseOption = new Option<double>("--pause") { Description = "Seconds to wait between questions.", HelpName = "seconds", DefaultValueFactory = _ => 2.0 };
var timeoutOption = new Option<int>("--timeout") { Description = "Seconds before one question is abandoned.", HelpName = "seconds", DefaultValueFactory = _ => 300 };
var parallelOption = new Option<int>("--parallel") { Description = "How many questions to ask at once (1-4).", HelpName = "n", DefaultValueFactory = _ => 1 };
var command = new RootCommand(
    "Send a question set to one hosted agent version and record what happened. Each question runs in a fresh session "
    + "and conversation pinned to the chosen version, so live portal traffic is unaffected. Questions run one at a time "
    + "unless --parallel is set. Results stay in ignored .azure/<environment>/questions/ storage. This makes billable calls.");
foreach (var builtIn in command.Options.OfType<VersionOption>().ToList())
{
    command.Options.Remove(builtIn); // --version is the agent version here.
}

foreach (var option in (Option[])[setOption, versionOption, repeatsOption, limitOption, pauseOption, timeoutOption, parallelOption])
{
    command.Options.Add(option);
}

command.SetAction((parseResult, cancellationToken) => QuestionRunner.RunAsync(
    parseResult.GetValue(setOption)!,
    parseResult.GetValue(versionOption)!,
    parseResult.GetValue(repeatsOption),
    parseResult.GetValue(limitOption),
    parseResult.GetValue(pauseOption),
    parseResult.GetValue(timeoutOption),
    parseResult.GetValue(parallelOption),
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

internal static class QuestionRunner
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> RunAsync(string set, string version, int repeats, int? limit, double pause, int timeout, int parallel, CancellationToken cancellationToken)
    {
        if (repeats < 1)
        {
            throw new ScriptException("--repeats must be at least 1");
        }

        if (parallel is < 1 or > 4)
        {
            throw new ScriptException("--parallel must be between 1 and 4");
        }

        var root = RepositoryPaths.FindRoot();
        var problems = QuestionSets.Validate(root);
        if (problems.Count > 0)
        {
            throw new ScriptException("Question sets are not ready:\n- " + string.Join("\n- ", problems));
        }

        var questions = QuestionSets.LoadSet(root, set);
        // Python's rows[:limit]: a negative limit leaves out questions at the end.
        var rows = limit is { } count ? questions.Take(count >= 0 ? count : Math.Max(0, questions.Count + count)).ToList() : [.. questions];
        var environment = AzdEnv.Current.TryGet("AZURE_ENV_NAME")
            ?? throw new ScriptException("azd environment value AZURE_ENV_NAME is not set; select the session environment first.");
        var folder = Path.Combine(root, ".azure", environment, "questions");
        Directory.CreateDirectory(folder);
        var startedAt = DateTimeOffset.UtcNow;
        var stamp = QuestionRuns.Stamp(startedAt);
        var resultsFile = Path.Combine(folder, $"{set}-v{version}-{stamp}.jsonl");
        var total = rows.Count * repeats;
        var window = new JsonObject
        {
            ["set"] = set,
            ["version"] = version,
            ["repeats"] = repeats,
            ["questions"] = rows.Count,
            ["started_at"] = QuestionRuns.IsoSeconds(startedAt),
            ["results"] = Path.GetRelativePath(root, resultsFile),
        };
        ConsoleOutput.Info($"Asking {total} questions from '{set}' against agent version {version}{(parallel > 1 ? $", {parallel} at a time" : "")}.");
        ConsoleOutput.Info($"Results: {Path.GetRelativePath(root, resultsFile)}");

        var jobs = Enumerable.Range(1, repeats).SelectMany(repeat => rows.Select(row => (Repeat: repeat, Row: row))).ToList();
        var records = new List<JsonObject>();
        var gate = new Lock();
        await using (var results = new StreamWriter(resultsFile, append: false, Utf8))
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = cancellationToken };
            await Parallel.ForEachAsync(jobs, options, async (job, token) =>
            {
                var result = await AskAsync(root, job.Row.Query, version, timeout, token);
                var record = QuestionRuns.Record(job.Row.Id, job.Row.Group, job.Row.Family, job.Repeat, version, DateTimeOffset.UtcNow, result);
                int answeredSoFar;
                lock (gate)
                {
                    records.Add(record);
                    results.Write(PythonJson.Dumps(record, ensureAscii: false) + "\n");
                    results.Flush();
                    answeredSoFar = records.Count;
                    ConsoleOutput.Info(QuestionRuns.Progress(answeredSoFar, total, record));
                }

                if (answeredSoFar < total)
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, pause)), token);
                }
            });
        }

        var errors = records.Count(record => record["ok"]?.GetValue<bool>() != true);
        window["finished_at"] = QuestionRuns.IsoSeconds(DateTimeOffset.UtcNow);
        window["errors"] = errors;
        var windowFile = Path.Combine(folder, $"{set}-v{version}-latest.json");
        File.WriteAllText(windowFile, PythonJson.Dumps(window, indent: 2) + "\n", Utf8);
        var summary = QuestionRuns.Report(records);
        var summaryFile = Path.Combine(folder, $"{set}-v{version}-{stamp}.md");
        File.WriteAllText(summaryFile, summary + "\n", Utf8);
        ConsoleOutput.Info("");
        ConsoleOutput.Info(summary);
        if (errors > 0)
        {
            ConsoleOutput.Info($"\n{errors} question(s) did not get an answer. They are recorded as errors, not as poor answers.");
        }

        ConsoleOutput.Result(new JsonObject
        {
            ["results"] = Relative(root, resultsFile),
            ["summary"] = Relative(root, summaryFile),
            ["window"] = Relative(root, windowFile),
            ["questions"] = rows.Count,
            ["asked"] = records.Count,
            ["answered"] = records.Count - errors,
            ["errors"] = errors,
        });
        return 0;
    }

    // One question through the agent endpoint: a new hosted-agent session and conversation pinned to the version.
    private static async Task<JsonObject> AskAsync(string root, string query, string version, int timeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var result = await Cli.RunAsync(
            "azd",
            ["ai", "agent", "invoke", "--version", version, "--protocol", "responses", "--new-session", "--new-conversation", "--output", "raw", "--no-prompt", query],
            new CliOptions
            {
                WorkingDirectory = Path.Combine(root, "src", "agent"),
                Environment = new Dictionary<string, string?> { ["AZURE_DEV_USER_AGENT"] = "microsoft_foundry_skill" },
                Timeout = TimeSpan.FromSeconds(timeout),
            },
            cancellationToken);
        var seconds = QuestionRuns.Seconds(clock.Elapsed);
        if (result.TimedOut)
        {
            return QuestionRuns.Failed(seconds, $"Timed out after {timeout.ToString(CultureInfo.InvariantCulture)} seconds", "");
        }

        return result.ExitCode == 0 && QuestionRuns.ParsePayload(result.StdOut) is { } payload
            ? QuestionRuns.Answered(seconds, EvidenceSummarizer.Summarize(payload))
            : QuestionRuns.Failed(seconds, result.StdErr, result.StdOut);
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');
}
