#!/usr/bin/env dotnet
#:package Azure.AI.Projects
#:package Azure.Identity
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _common/Foundry.cs
#:include _lib/AgentEndpoint.cs
#:include _lib/AgentVersionSwitch.cs

// Inspects or reroutes the contoso-travel endpoint to a retained version (steps 11 go-live and the live-version
// restore after a deploy). A port of scripts/switch-agent-version.py. Without --apply it is read-only. With --apply it
// updates the agent endpoint's version selector to send all traffic to --version (one FixedRatio rule at 100%, keeping
// the endpoint's protocol configuration), then reads the endpoint back to verify. Switching does not rebuild an image or
// create a version; start a new conversation after switching, and use the reported previous version to restore.
//
//   dotnet run --file src/scripts/switch-agent-version.cs -- --version 3 [--apply]
//
// stdout: one JSON line {"agent", "previous_version", "target_version", "target_status", "applied"} (plus
// "verified_version" after an update); "previous_version" is the live version, with "@latest" resolved to its number.
// Exit codes: 0 done, 1 the target version is missing or not active, the update did not take, or an Azure call failed,
// 2 bad arguments or no endpoint, 130 Ctrl+C.
using System.ClientModel;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json.Nodes;
using Azure.AI.Projects.Agents;
using ContosoTravel.Scripts;

var versionOption = new Option<string>("--version") { Description = "Retained active version to receive all endpoint traffic.", HelpName = "number", Required = true };
var agentOption = new Option<string>("--agent") { Description = "Hosted Agent name.", HelpName = "name", DefaultValueFactory = _ => "contoso-travel" };
var endpointOption = new Option<string?>("--project-endpoint")
{
    Description = "Foundry project endpoint; defaults to FOUNDRY_PROJECT_ENDPOINT, AZURE_AI_PROJECT_ENDPOINT, or the azd environment.",
    HelpName = "url",
};
var applyOption = new Option<bool>("--apply") { Description = "Apply the endpoint update. Default is read-only." };
var command = new RootCommand(
    "Inspect or reroute the contoso-travel endpoint to a retained version. Without --apply the command is read-only. "
    + "Switching is a control-plane endpoint update; it does not rebuild an image or create a version. Start a new "
    + "conversation after switching. Use the reported previous version to restore.");
foreach (var builtIn in command.Options.OfType<VersionOption>().ToList())
{
    command.Options.Remove(builtIn); // --version is the agent version here.
}

foreach (var option in (Option[])[versionOption, agentOption, endpointOption, applyOption])
{
    command.Options.Add(option);
}

command.SetAction((parseResult, cancellationToken) => Switch.RunAsync(
    parseResult.GetValue(versionOption)!,
    parseResult.GetValue(agentOption)!,
    parseResult.GetValue(endpointOption),
    parseResult.GetValue(applyOption),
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

internal static class Switch
{
    public static async Task<int> RunAsync(string version, string agentName, string? endpoint, bool apply, CancellationToken cancellationToken)
    {
        endpoint = NonEmpty(endpoint)
            ?? NonEmpty(Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT"))
            ?? NonEmpty(Environment.GetEnvironmentVariable("AZURE_AI_PROJECT_ENDPOINT"))
            ?? AzdEnv.Current.TryGet("FOUNDRY_PROJECT_ENDPOINT")
            ?? throw new ScriptException("Set FOUNDRY_PROJECT_ENDPOINT or pass --project-endpoint.", exitCode: 2);
        var agents = Foundry.CreateProjectClient(endpoint).AgentAdministrationClient;
        try
        {
            var details = await agents.GetAgentAsync(agentName, cancellationToken);
            var (previous, _) = AgentEndpoint.LiveVersion(Foundry.Object(details.GetRawResponse()));
            JsonObject target;
            try
            {
                target = Foundry.Object(await agents.GetAgentVersionAsync(agentName, version, Foundry.Options(cancellationToken)));
            }
            catch (ClientResultException ex) when (ex.Status == 404)
            {
                throw new ScriptException($"Target version {version} of {agentName} does not exist.");
            }

            var status = Foundry.Text(target["status"]);
            var targetStatus = AgentVersionSwitch.StatusValue(status);
            if (targetStatus != "active")
            {
                throw new ScriptException($"Target version {version} is not active/ready: {status ?? "None"}");
            }

            string? verified = null;
            if (AgentVersionSwitch.NeedsUpdate(apply, previous, version))
            {
                // One rule with all traffic, keeping the endpoint's protocols; the PATCH is a merge, so other endpoint settings stay.
                var update = new PatchAgentOptions
                {
                    AgentEndpoint = new AgentEndpointConfiguration
                    {
                        VersionSelector = new VersionSelector { VersionSelectionRules = { new FixedRatioVersionSelectionRule(version, 100) } },
                        ProtocolConfiguration = details.Value.AgentEndpoint?.ProtocolConfiguration,
                    },
                };
                await agents.PatchAgentAsync(agentName, update, cancellationToken);
                (verified, _) = AgentEndpoint.LiveVersion(Foundry.Object(await agents.GetAgentAsync(agentName, Foundry.Options(cancellationToken))));
                if (verified != version)
                {
                    throw new ScriptException("Endpoint update returned without routing the target version.");
                }
            }

            ConsoleOutput.Result(AgentVersionSwitch.Report(agentName, previous, version, targetStatus, apply, verified));
            return 0;
        }
        catch (ClientResultException ex)
        {
            throw new ScriptException($"Foundry returned {ex.Status} for agent {agentName}: {ex.Message.Split('\n')[0]}");
        }
    }

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
