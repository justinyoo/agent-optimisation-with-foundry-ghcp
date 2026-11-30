#!/usr/bin/env dotnet
#:package Azure.Identity
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _lib/AzureRest.cs
#:include _lib/AgentEndpoint.cs
#:include _lib/ResultQuery.cs

// Reports a hosted agent's versions: whether it exists, its latest version and status, the live version (the one the
// agent endpoint and the portal serve, from the endpoint's version selector; "@latest" resolves to the latest
// version), and optionally one version's status. Read-only. Replaces what scripts/_common.sh read with
// switch-agent-version.py | jq (live_version), the agent check in scripts/02-setup.sh, and the agent identity lookup
// of the agent postdeploy hook.
//
//   dotnet run --file src/scripts/agent-status.cs [-- --agent contoso-travel] [--version 3] [--query live_version]
//
// stdout: one JSON line {"agent", "exists", "state", "latest_version", "latest_status", "live_version", "live_status",
// "live_selector", "version", "version_status", "instance_principal_id"}; with --query, those fields as text lines.
// A missing agent is an answer (exists false), not an error. Exit codes: 0 answered, 1 Azure error, 2 bad arguments or
// no endpoint, 4 not signed in.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;

var agentOption = new Option<string>("--agent")
{
    Description = "Hosted agent name.",
    HelpName = "name",
    DefaultValueFactory = _ => "contoso-travel",
};
var endpointOption = new Option<string>("--endpoint")
{
    Description = "Foundry project endpoint (default: FOUNDRY_PROJECT_ENDPOINT from the azd environment).",
    HelpName = "url",
};
var versionOption = new Option<string>("--version")
{
    Description = "Also report this version's status (version and version_status).",
    HelpName = "number",
};
var queryOption = new Option<string>("--query") { Description = ResultQuery.Description, HelpName = "fields" };
var command = new RootCommand("Reports a hosted agent's latest and live versions and their status. Read-only.");
foreach (var builtIn in command.Options.OfType<VersionOption>().ToList())
{
    command.Options.Remove(builtIn); // --version is an agent version here.
}

command.Options.Add(agentOption);
command.Options.Add(endpointOption);
command.Options.Add(versionOption);
command.Options.Add(queryOption);
command.SetAction((parseResult, cancellationToken) => AgentStatus.RunAsync(
    parseResult.GetValue(agentOption)!,
    parseResult.GetValue(endpointOption),
    parseResult.GetValue(versionOption),
    parseResult.GetValue(queryOption),
    cancellationToken));

var parsed = command.Parse(args);
if (parsed.Action is ParseErrorAction)
{
    foreach (var error in parsed.Errors)
    {
        ConsoleOutput.Error(error.Message);
    }

    Console.Error.WriteLine("Run with --help to see the options.");
    return 2;
}

return await ConsoleOutput.RunAsync(cancellationToken => parsed.InvokeAsync(
    new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
    cancellationToken));

internal static class AgentStatus
{
    public static async Task<int> RunAsync(string agentName, string? endpoint, string? version, string? query, CancellationToken cancellationToken)
    {
        var environment = AzdEnv.Current;
        endpoint = (string.IsNullOrWhiteSpace(endpoint) ? environment.Require("FOUNDRY_PROJECT_ENDPOINT") : endpoint).TrimEnd('/');
        var account = await AzureLogin.ShowAsync(environment.TryGet("AZURE_SUBSCRIPTION_ID"), exitCode: 4, cancellationToken);
        using var azure = AzureRest.ForTenant(account.TenantId, signInExitCode: 4);

        var agentUrl = $"{endpoint}/agents/{Uri.EscapeDataString(agentName)}";
        var response = await azure.GetAsync($"{agentUrl}?api-version=v1", AzureRest.FoundryScope, cancellationToken);
        var result = new JsonObject
        {
            ["agent"] = agentName,
            ["exists"] = false,
            ["state"] = null,
            ["latest_version"] = null,
            ["latest_status"] = null,
            ["live_version"] = null,
            ["live_status"] = null,
            ["live_selector"] = null,
            ["version"] = version,
            ["version_status"] = null,
            ["instance_principal_id"] = null,
        };
        if (response.Status == 404)
        {
            if (query is null)
            {
                ConsoleOutput.Info($"{agentName} does not exist in this Foundry project yet.");
            }

            if (version is not null)
            {
                result["version_status"] = "missing";
            }

            ResultQuery.Write(result, query);
            return 0;
        }

        if (!response.IsSuccess || response.Json is not JsonObject agent)
        {
            throw new ScriptException($"Could not read agent {agentName}: {response.Describe()}");
        }

        var latest = AgentEndpoint.LatestVersion(agent);
        var latestStatus = AgentEndpoint.LatestStatus(agent);
        var (live, selector) = AgentEndpoint.LiveVersion(agent);
        var liveStatus = live == latest ? latestStatus : await VersionStatusAsync(azure, agentUrl, live, cancellationToken);
        result["exists"] = true;
        result["state"] = Text(agent["state"]);
        result["latest_version"] = latest;
        result["latest_status"] = latestStatus;
        result["live_version"] = live;
        result["live_status"] = liveStatus;
        result["live_selector"] = selector;
        result["instance_principal_id"] = Text(agent["instance_identity"]?["principal_id"]);
        if (version is not null)
        {
            result["version_status"] = version == latest ? latestStatus
                : version == live ? liveStatus
                : await VersionStatusAsync(azure, agentUrl, version, cancellationToken);
        }

        if (query is null)
        {
            ConsoleOutput.Info(
                $"{agentName}: live version {live ?? "none"} ({liveStatus ?? "unknown"}), latest version {latest ?? "none"} ({latestStatus ?? "unknown"})"
                + (version is null ? "." : $", version {version} {result["version_status"]}."));
        }

        ResultQuery.Write(result, query);
        return 0;
    }

    // The status of one version, "missing" when it does not exist, or null when there is no version to look up.
    private static async Task<string?> VersionStatusAsync(AzureRest azure, string agentUrl, string? version, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(version))
        {
            return null;
        }

        var response = await azure.GetAsync($"{agentUrl}/versions/{Uri.EscapeDataString(version)}?api-version=v1", AzureRest.FoundryScope, cancellationToken);
        if (response.Status == 404)
        {
            return "missing";
        }

        return response.IsSuccess
            ? Text(response.Object["status"])
            : throw new ScriptException($"Could not read version {version}: {response.Describe()}");
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
