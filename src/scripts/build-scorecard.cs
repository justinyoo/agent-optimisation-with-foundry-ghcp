#!/usr/bin/env dotnet
#:package Azure.AI.Projects
#:package Azure.Identity
#:package System.CommandLine
#:package YamlDotNet
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _common/Foundry.cs
#:include _lib/PyYaml.cs
#:include _lib/ScorecardDraft.cs

// Builds the travel scorecard (rubric evaluator) from v1 traces (step 06). A port of build_scorecard.py. The default
// is a local check of the question sets and data/scorecard-guidance.json. --apply uploads the testing and exploring
// sets as the Foundry datasets contoso-travel-testing and contoso-travel-exploring (version 1, reused when it exists,
// tagged with the file's SHA-256 so a changed file is reported), then drafts the scorecard from four sources: the v1
// traces of step 04, the v1 agent, the exploring dataset, and the guidance plus the Insights findings of step 05. An
// existing scorecard is reused, never replaced. The review copy goes to .azure/<environment>/scorecard/<name>-v<N>.json.
//
//   dotnet run --file src/scripts/build-scorecard.cs [-- --apply]
//
// stdout: one JSON line, {"check", "scorecard", "guidance_sha256"} for the local check, or {"datasets", "scorecard",
// "version", "reused", "operation_id", "review_file"} with --apply. Exit codes: 0 done, 1 a check or Azure call failed,
// 2 bad arguments, 130 Ctrl+C.
#pragma warning disable SCME0006 // EvaluatorGenerationJobs.CreateAsync returns the experimental System.ClientModel OperationResult.

using System.ClientModel;
using System.ClientModel.Primitives;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using Azure.AI.Projects;
using Azure.AI.Projects.Evaluation;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var applyOption = new Option<bool>("--apply") { Description = "Upload question sets and draft the scorecard." };
var endpointOption = new Option<string?>("--project-endpoint") { Description = "Foundry project endpoint (default: FOUNDRY_PROJECT_ENDPOINT).", HelpName = "url" };
var modelOption = new Option<string>("--model-deployment") { Description = "Deployment that drafts the scorecard.", HelpName = "name", DefaultValueFactory = _ => "gpt-5.4-mini" };
var pollOption = new Option<int>("--poll-interval") { Description = "Seconds between draft status checks.", HelpName = "seconds", DefaultValueFactory = _ => 10 };
var command = new RootCommand(
    "Build the travel scorecard (rubric evaluator) from v1 traces. Without --apply, only the local inputs are checked. "
    + "--apply uploads the testing and exploring question sets as Foundry datasets and drafts the scorecard from the v1 "
    + "traces recorded by step 04, the Insights findings saved by step 05, and data/scorecard-guidance.json. It reuses "
    + "an existing scorecard instead of creating a duplicate. Review the saved draft before scoring any version.")
{
    applyOption, endpointOption, modelOption, pollOption,
};
command.SetAction((parseResult, cancellationToken) => Scorecard.RunAsync(
    parseResult.GetValue(applyOption),
    parseResult.GetValue(endpointOption),
    parseResult.GetValue(modelOption)!,
    parseResult.GetValue(pollOption),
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

internal static class Scorecard
{
    private static readonly HashSet<string> Terminal = ["succeeded", "failed", "canceled", "cancelled"];
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<int> RunAsync(bool apply, string? endpoint, string modelDeployment, int pollInterval, CancellationToken cancellationToken)
    {
        var root = RepositoryPaths.FindRoot();
        var problems = QuestionSets.Validate(root);
        if (problems.Count > 0)
        {
            throw new ScriptException("Question sets are not ready:\n- " + string.Join("\n- ", problems));
        }

        var sets = QuestionSets.Load(root);
        var guidancePath = Path.Combine(root, "data", "scorecard-guidance.json");
        var guidance = ScorecardDraft.CheckGuidance(JsonNode.Parse(File.ReadAllText(guidancePath)));
        var guidanceSha = TextHash.Sha256File(guidancePath);
        foreach (var (set, dataset) in ScorecardDraft.Datasets)
        {
            ConsoleOutput.Info($"{dataset}: {sets[set].Count} questions, SHA256 {TextHash.Sha256File(QuestionSets.PathFor(root, set))}");
        }

        var name = Foundry.Text(guidance["name"]) ?? throw new ScriptException("scorecard guidance name must be text");
        ConsoleOutput.Info($"Scorecard: {name} (guidance SHA256 {guidanceSha})");
        ConsoleOutput.Info($"Judge deployment: {modelDeployment}");
        if (!apply)
        {
            ConsoleOutput.Info("Local check passed. No Azure changes made; add --apply to build the scorecard.");
            ConsoleOutput.Result(new JsonObject { ["check"] = "passed", ["scorecard"] = name, ["guidance_sha256"] = guidanceSha });
            return 0;
        }

        var environment = AzdEnv.Current.TryGet("AZURE_ENV_NAME");
        endpoint = Foundry.Endpoint(endpoint);
        if (environment is null || endpoint is null)
        {
            throw new ScriptException("Select the session azd environment first.");
        }

        var project = Foundry.CreateProjectClient(endpoint);
        var datasets = new JsonArray();
        foreach (var (set, dataset) in ScorecardDraft.Datasets)
        {
            datasets.Add((JsonNode)await UploadDatasetAsync(project.Datasets, dataset, QuestionSets.PathFor(root, set), cancellationToken));
        }

        var (scorecard, operationId) = await DraftAsync(project, guidance, modelDeployment, pollInterval, root, environment, cancellationToken);
        var scorecardName = Foundry.Text(scorecard["name"]) ?? name;
        var version = Foundry.Text(scorecard["version"]) ?? scorecard["version"]?.ToJsonString() ?? "";
        var folder = Path.Combine(root, ".azure", environment, "scorecard");
        Directory.CreateDirectory(folder);
        var reviewFile = Path.Combine(folder, $"{scorecardName}-v{version}.json");
        File.WriteAllText(reviewFile, PythonJson.Dumps(scorecard, indent: 2) + "\n", Utf8);
        ConsoleOutput.Info($"Scorecard ready: {scorecardName} v{version}");
        ConsoleOutput.Info($"Review it in Foundry or in {Path.GetRelativePath(root, reviewFile)} before scoring any version.");
        if (EvalConfigEvaluator(root) is { } expected && expected != (scorecardName, version))
        {
            ConsoleOutput.Info(expected.Name == scorecardName
                ? $"Note: src/agent/eval.yaml expects version {expected.Version}. Update it if you deliberately created a new version."
                : $"Note: src/agent/eval.yaml scores with {expected.Name}, not {scorecardName}. Make them match before scoring.");
        }

        ConsoleOutput.Result(new JsonObject
        {
            ["datasets"] = datasets,
            ["scorecard"] = scorecardName,
            ["version"] = version,
            ["reused"] = operationId is null,
            ["operation_id"] = operationId,
            ["review_file"] = Path.GetRelativePath(root, reviewFile).Replace('\\', '/'),
        });
        return 0;
    }

    // Python reuses version 1 whenever it exists and never compares contents. This port also tags each upload with
    // the file's SHA-256, so a reused dataset whose local file has changed since is reported.
    private static async Task<JsonObject> UploadDatasetAsync(AIProjectDatasetsOperations datasets, string name, string path, CancellationToken cancellationToken)
    {
        var sha = TextHash.Sha256File(path);
        try
        {
            var existing = Foundry.Object(await datasets.GetDatasetAsync(name, ScorecardDraft.DatasetVersion, Foundry.Options(cancellationToken)));
            ConsoleOutput.Info($"Reusing dataset {name} v{ScorecardDraft.DatasetVersion}");
            var recorded = Foundry.Text((existing["tags"] as JsonObject)?["sha256"]);
            if (recorded is not null && recorded != sha)
            {
                ConsoleOutput.Warn($"{name} v{ScorecardDraft.DatasetVersion} was uploaded from different content (SHA256 {recorded}); the local file is {sha}. Delete the dataset to upload the new questions.");
            }

            return DatasetResult(name, reused: true, recorded, sha);
        }
        catch (ClientResultException ex) when (ex.Status == 404)
        {
        }

        await datasets.UploadFileAsync(name, ScorecardDraft.DatasetVersion, path);
        ConsoleOutput.Info($"Uploaded dataset {name} v{ScorecardDraft.DatasetVersion}");
        try
        {
            var current = Foundry.Object(await datasets.GetDatasetAsync(name, ScorecardDraft.DatasetVersion, Foundry.Options(cancellationToken)));
            if (current["tags"] is not JsonObject tags)
            {
                tags = [];
                current["tags"] = tags;
            }

            tags["sha256"] = sha;
            await datasets.CreateOrUpdateAsync(name, ScorecardDraft.DatasetVersion, Foundry.Content(current), Foundry.Options(cancellationToken));
            return DatasetResult(name, reused: false, sha, sha);
        }
        catch (ClientResultException ex)
        {
            ConsoleOutput.Warn($"Could not tag {name} v{ScorecardDraft.DatasetVersion} with its SHA256: {ex.Status} {ex.Message.Split('\n')[0]}");
            return DatasetResult(name, reused: false, null, sha);
        }
    }

    // Returns the scorecard JSON and, for a new draft, the Operation-Id it was requested with.
    private static async Task<(JsonObject Scorecard, string? OperationId)> DraftAsync(
        AIProjectClient project, JsonObject guidance, string modelDeployment, int pollInterval, string root, string environment, CancellationToken cancellationToken)
    {
        var name = Foundry.Text(guidance["name"])!;
        var versions = new List<JsonObject>();
        try
        {
            versions = await Foundry.ListAsync(project.Evaluators.GetVersionsAsync(name, (string?)null, 100, Foundry.Options(cancellationToken)), cancellationToken);
        }
        catch (ClientResultException ex) when (ex.Status == 404)
        {
        }

        if (ScorecardDraft.LatestVersion(versions) is { } latest)
        {
            ConsoleOutput.Info($"Reusing scorecard {Foundry.Text(latest["name"])} v{Foundry.Text(latest["version"])}");
            return (latest, null);
        }

        var windowFile = Path.Combine(root, ".azure", environment, "questions", "exploring-v1-latest.json");
        if (!File.Exists(windowFile))
        {
            throw new ScriptException("No v1 exploring run found. Run step 04 with --set exploring --version 1 first.");
        }

        var (start, end) = ScorecardDraft.TraceWindow(JsonNode.Parse(File.ReadAllText(windowFile)));
        var findings = LoadFindings(root, environment);
        ConsoleOutput.Info($"Drafting from v1 traces between {ScorecardDraft.Iso(start)} and {ScorecardDraft.Iso(end)}");
        var prompt = ScorecardDraft.GenerationPrompt(
            guidance,
            findings,
            ScorecardDraft.ReadText(Path.Combine(root, "src", "agent", ".agent_configs", "baseline", "instructions.md")),
            ScorecardDraft.ReadText(Path.Combine(root, "data", "fixtures", "policy", "contoso-travel-policy.md")));
        var inputs = new EvaluatorGenerationInputs(
            sources:
            [
                new TracesEvaluatorGenerationJobSource(start)
                {
                    Description = "v1 traces from the exploring questions.",
                    AgentName = ScorecardDraft.AgentName,
                    AgentVersion = "1",
                    EndsAt = end,
                },
                new AgentEvaluatorGenerationJobSource(ScorecardDraft.AgentName) { Description = "The v1 Hosted Agent and its tools.", AgentVersion = "1" },
                new DatasetEvaluatorGenerationJobSource(ScorecardDraft.DatasetName("exploring"))
                {
                    Description = "Exploring questions with expected outcomes.",
                    Version = ScorecardDraft.DatasetVersion,
                },
                new PromptEvaluatorGenerationJobSource(prompt) { Description = "Guidance, Insights findings, v1 instructions, and Contoso travel policy." },
            ],
            model: modelDeployment,
            evaluatorName: name)
        {
            EvaluatorDisplayName = Foundry.Text(guidance["display_name"]),
            Description = Foundry.Text(guidance["description"]),
        };

        // The ID hashes the whole request, so a retry of the same request returns the same job and changed inputs get a new one.
        var request = JsonNode.Parse(((IPersistableModel<EvaluatorGenerationInputs>)inputs).Write(ModelReaderWriterOptions.Json).ToString())!;
        var operationId = ScorecardDraft.OperationId(request);
        OperationResult operation;
        try
        {
            operation = await project.EvaluatorGenerationJobs.CreateAsync(waitUntilCompleted: false, inputs, operationId, cancellationToken);
        }
        catch (ClientResultException ex) when (ex.Status == 409)
        {
            throw new ScriptException($"Foundry refused the draft request: Operation-Id {operationId} was already used with different inputs. {ex.Message.Split('\n')[0]}");
        }

        var started = Foundry.Object(operation.GetRawResponse());
        var jobId = Foundry.Text(started["id"]) ?? throw new ScriptException($"The draft response has no id: {started.ToJsonString()}");
        ConsoleOutput.Info($"Scorecard draft started: {jobId}");
        ConsoleOutput.Info($"Operation ID: {operationId}");

        JsonObject? job = null;
        var status = "";
        for (var attempt = 0; attempt < 180; attempt++)
        {
            job = Foundry.Object(await project.EvaluatorGenerationJobs.GetAsync(jobId, Foundry.Options(cancellationToken)));
            status = (Foundry.Text(job["status"]) ?? "").ToLowerInvariant();
            ConsoleOutput.Info($"Draft status: {status}");
            if (Terminal.Contains(status))
            {
                break;
            }

            await Task.Delay(TimeSpan.FromSeconds(pollInterval), cancellationToken);
        }

        if (!Terminal.Contains(status))
        {
            throw new ScriptException($"Scorecard draft {jobId} did not finish within the polling window");
        }

        if (status != "succeeded")
        {
            throw new ScriptException($"Scorecard draft {jobId} ended as {status}: {PythonJson.Dumps(job)}");
        }

        var result = job!["result"] as JsonObject ?? [];
        var resultName = Foundry.Text(result["name"]) ?? throw new ScriptException($"Scorecard draft {jobId} returned no evaluator name: {PythonJson.Dumps(job)}");
        var resultVersion = Foundry.Text(result["version"]) ?? result["version"]?.ToJsonString() ?? "";
        return (Foundry.Object(await project.Evaluators.GetVersionAsync(resultName, resultVersion, Foundry.Options(cancellationToken))), operationId);
    }

    private static JsonArray LoadFindings(string root, string environment)
    {
        var findingsFile = Path.Combine(root, ".azure", environment, "insights", "findings.json");
        if (!File.Exists(findingsFile))
        {
            ConsoleOutput.Info("No saved Insights findings; drafting from traces and guidance only.");
            return [];
        }

        return JsonNode.Parse(File.ReadAllText(findingsFile)) as JsonArray
            ?? throw new ScriptException($"{findingsFile} must hold a JSON list of findings (run step 05 again).");
    }

    // The scorecard that step 07 scores with: evaluators[0] in src/agent/eval.yaml, or null when it cannot be read.
    private static (string Name, string Version)? EvalConfigEvaluator(string root)
    {
        try
        {
            var settings = PyYaml.Load(File.ReadAllText(Path.Combine(root, "src", "agent", "eval.yaml")));
            var evaluator = ((settings as JsonObject)?["evaluators"] as JsonArray)?.FirstOrDefault() as JsonObject;
            return Foundry.Text(evaluator?["name"]) is { } name && evaluator?["version"] is JsonValue version
                ? (name, Foundry.Text(version) ?? version.ToJsonString())
                : null;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or YamlDotNet.Core.YamlException)
        {
            return null;
        }
    }

    private static JsonObject DatasetResult(string name, bool reused, string? recorded, string local) => new()
    {
        ["name"] = name,
        ["version"] = ScorecardDraft.DatasetVersion,
        ["reused"] = reused,
        ["recorded_sha256"] = recorded,
        ["local_sha256"] = local,
    };
}
