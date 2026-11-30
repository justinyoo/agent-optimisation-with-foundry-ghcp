#!/usr/bin/env dotnet
#:package Azure.AI.Projects
#:package Azure.Identity
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _common/Foundry.cs
#:include _lib/InsightFindings.cs

// Inspects or runs Agent Insights for the deployed Contoso Travel agent (step 05). A port of run_agent_insights.py:
// the same monitor rules (refuse more than one monitor or a different judge, create a disabled monitor only with
// --run, wait for an active run instead of starting a second one) and the same findings file.
//
//   dotnet run --file src/scripts/run-agent-insights.cs -- --run --lookback-hours 3 --model-deployment insights-judge \
//     --save .azure/<environment>/insights/findings.json
//
// --save writes the findings without IDs as json.dumps(findings, indent=2), the file step 06 drafts the scorecard from.
// stdout: one JSON line {"monitor_id", "run_id", "status", "findings", "saved"}; the run history, progress, and
// findings go to stderr. Exit codes: 0 done, 1 the run failed (its JSON is printed) or a monitor rule stopped the run,
// 2 bad arguments, 130 Ctrl+C.
#pragma warning disable AAIP001 // AgentInsightMonitors and its models are experimental in Azure.AI.Projects 3.x.
#pragma warning disable SCME0006 // CreateRunAsync returns the experimental System.ClientModel OperationResult.

using System.ClientModel.Primitives;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using Azure.AI.Projects;
using Azure.AI.Projects.Memory;
using ContosoTravel.Scripts;

var runOption = new Option<bool>("--run") { Description = "Start one on-demand Insights run." };
var lookbackOption = new Option<int>("--lookback-hours") { Description = "Hours of traces the run reads.", HelpName = "hours", DefaultValueFactory = _ => 3 };
var endpointOption = new Option<string?>("--project-endpoint") { Description = "Foundry project endpoint (default: FOUNDRY_PROJECT_ENDPOINT).", HelpName = "url" };
var agentOption = new Option<string>("--agent-name") { Description = "Hosted agent name.", HelpName = "name", DefaultValueFactory = _ => "contoso-travel" };
var modelOption = new Option<string?>("--model-deployment") { Description = "Judge deployment (default: FOUNDRY_MODEL_NAME, AZURE_AI_INSIGHTS_JUDGE_DEPLOYMENT_NAME, or insights-judge).", HelpName = "name" };
var saveOption = new Option<string?>("--save") { Description = "Save findings (without IDs) to this JSON file.", HelpName = "file" };
var command = new RootCommand(
    "Inspect the existing Agent Insights monitor. Add --run to start one on-demand analysis without deleting or "
    + "resetting monitor state.")
{
    runOption, lookbackOption, endpointOption, agentOption, modelOption, saveOption,
};
command.SetAction((parseResult, cancellationToken) => Insights.RunAsync(
    parseResult.GetValue(runOption),
    parseResult.GetValue(lookbackOption),
    parseResult.GetValue(endpointOption),
    parseResult.GetValue(agentOption)!,
    parseResult.GetValue(modelOption),
    parseResult.GetValue(saveOption),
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

internal static class Insights
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(20);
    private static readonly string[] RequestIdHeaders = ["apim-request-id", "x-ms-request-id", "x-request-id"];

    public static async Task<int> RunAsync(bool run, int lookbackHours, string? endpoint, string agentName, string? modelDeployment, string? save, CancellationToken cancellationToken)
    {
        if (lookbackHours < 1)
        {
            throw new ScriptException("--lookback-hours must be at least 1");
        }

        var judge = NonEmpty(modelDeployment)
            ?? NonEmpty(Environment.GetEnvironmentVariable("FOUNDRY_MODEL_NAME"))
            ?? AzdEnv.Current.TryGet("AZURE_AI_INSIGHTS_JUDGE_DEPLOYMENT_NAME")
            ?? "insights-judge";
        endpoint = Foundry.Endpoint(endpoint) ?? throw new ScriptException("Set FOUNDRY_PROJECT_ENDPOINT or select an azd environment that defines it.");

        var monitors = Foundry.CreateProjectClient(endpoint).AgentInsightMonitors;
        var existing = new List<AgentInsightMonitorListItem>();
        await foreach (var item in monitors.GetAllAsync(agentName: agentName, limit: 100, cancellationToken: cancellationToken))
        {
            existing.Add(item);
        }

        if (existing.Count > 1)
        {
            throw new ScriptException($"Found {existing.Count} monitors for {agentName}; refusing to choose one.");
        }

        string monitorId;
        if (existing.Count == 1)
        {
            var monitor = (await monitors.GetAsync(existing[0].Id, cancellationToken)).Value;
            monitorId = monitor.Id;
            ConsoleOutput.Info($"Using monitor: {monitor.Id}");
            ConsoleOutput.Info($"Agent: {monitor.AgentName}");
            ConsoleOutput.Info($"Judge deployment: {monitor.ModelDeploymentName}");
            if (monitor.ModelDeploymentName != judge)
            {
                throw new ScriptException($"Monitor uses '{monitor.ModelDeploymentName}', expected '{judge}'. Update it explicitly in Foundry before running.");
            }
        }
        else if (!run)
        {
            throw new ScriptException("No monitor exists. Re-run with --run to create a disabled monitor and start analysis.");
        }
        else
        {
            var created = (await monitors.CreateAsync(new AgentInsightMonitorCreate(agentName, judge) { Enabled = false }, cancellationToken)).Value;
            monitorId = created.Id;
            ConsoleOutput.Info($"Created disabled monitor: {created.Id}");
        }

        var runs = await Foundry.ListAsync(monitors.GetRunsAsync(monitorId, limit: 10, order: MemoryStoreListOrder.Descending, cancellationToken: cancellationToken), cancellationToken);
        ConsoleOutput.Info($"Recent runs: {runs.Count}");
        foreach (var item in runs)
        {
            ConsoleOutput.Info(InsightFindings.RunLine(item));
        }

        if (!run)
        {
            var saved = save is null ? (int?)null : Save(await ListInsightsAsync(monitors, monitorId, cancellationToken), save);
            ConsoleOutput.Result(Result(monitorId, null, null, saved, save));
            return 0;
        }

        // Only one run can be active per monitor, so wait for it rather than starting another.
        var active = runs.FirstOrDefault(InsightFindings.IsActive);
        if (active is not null)
        {
            var activeId = Foundry.Text(active["id"]) ?? throw new ScriptException($"The active run has no id: {active.ToJsonString()}");
            ConsoleOutput.Info($"A run is already in progress ({activeId}); waiting for it instead of starting another.");
            var (waited, _) = await WaitAsync(monitors, monitorId, activeId, cancellationToken);
            var status = InsightFindings.Status(waited);
            ConsoleOutput.Info($"Run status: {status}");
            if (status != "succeeded")
            {
                ConsoleOutput.Info(InsightFindings.Dump(waited));
                ConsoleOutput.Result(Result(monitorId, activeId, status, null, null));
                return 1;
            }

            return await FinishAsync(monitors, monitorId, activeId, status, save, cancellationToken);
        }

        var operationId = Guid.NewGuid().ToString();
        var operation = await monitors.CreateRunAsync(waitUntilCompleted: false, monitorId, new AgentInsightRunCreate { LookbackHours = lookbackHours }, operationId, cancellationToken);
        var started = Foundry.Object(operation.GetRawResponse());
        var runId = Foundry.Text(started["id"]) ?? throw new ScriptException($"The new run has no id: {started.ToJsonString()}");
        ConsoleOutput.Info($"Started run: {runId}");
        ConsoleOutput.Info($"Operation ID: {operationId}");
        var (final, response) = await WaitAsync(monitors, monitorId, runId, cancellationToken);
        var finalStatus = InsightFindings.Status(final);
        if (finalStatus != "succeeded")
        {
            ConsoleOutput.Info("Run failed:");
            ConsoleOutput.Info(InsightFindings.Dump(final));
            ConsoleOutput.Info($"Request ID: {RequestId(response) ?? "unavailable"}");
            ConsoleOutput.Result(Result(monitorId, runId, finalStatus, null, null));
            return 1;
        }

        ConsoleOutput.Info($"Run status: {finalStatus}");
        foreach (var line in InsightFindings.ResultLines(final))
        {
            ConsoleOutput.Info(line);
        }

        return await FinishAsync(monitors, monitorId, runId, finalStatus, save, cancellationToken);
    }

    // Polls the run until it is no longer queued or running, and returns its JSON and the last response.
    private static async Task<(JsonObject Run, PipelineResponse Response)> WaitAsync(AgentInsightMonitors monitors, string monitorId, string runId, CancellationToken cancellationToken)
    {
        while (true)
        {
            var result = await monitors.GetRunAsync(monitorId, runId, Foundry.Options(cancellationToken));
            var response = result.GetRawResponse();
            var current = Foundry.Object(response);
            if (!InsightFindings.IsActive(current))
            {
                return (current, response);
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    private static async Task<int> FinishAsync(AgentInsightMonitors monitors, string monitorId, string runId, string status, string? save, CancellationToken cancellationToken)
    {
        var insights = await ListInsightsAsync(monitors, monitorId, cancellationToken);
        ConsoleOutput.Info($"Insights available: {insights.Count}");
        foreach (var insight in insights)
        {
            ConsoleOutput.Info(InsightFindings.InsightLine(insight));
        }

        var saved = save is null ? (int?)null : Save(insights, save);
        ConsoleOutput.Result(Result(monitorId, runId, status, saved ?? insights.Count, save));
        return 0;
    }

    private static Task<List<JsonObject>> ListInsightsAsync(AgentInsightMonitors monitors, string monitorId, CancellationToken cancellationToken) =>
        Foundry.ListAsync(monitors.GetInsightsAsync(monitorId, includeDetails: true, cancellationToken: cancellationToken), cancellationToken);

    // Keep the parts of each finding that describe the problem, without IDs.
    private static int Save(List<JsonObject> insights, string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, InsightFindings.FileText(insights), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ConsoleOutput.Info($"Saved {insights.Count} finding(s) for the scorecard draft: {path}");
        return insights.Count;
    }

    private static string? RequestId(PipelineResponse response)
    {
        foreach (var header in RequestIdHeaders)
        {
            if (response.Headers.TryGetValue(header, out var value) && !string.IsNullOrEmpty(value))
            {
                return value;
            }
        }

        return null;
    }

    private static JsonObject Result(string monitorId, string? runId, string? status, int? findings, string? saved) => new()
    {
        ["monitor_id"] = monitorId,
        ["run_id"] = runId,
        ["status"] = status,
        ["findings"] = findings,
        ["saved"] = saved,
    };

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
