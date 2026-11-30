using Azure.AI.Projects.Agents;
using ContosoTravel.Web.Core;

namespace ContosoTravel.Web.Services;

/// <summary>Reads the hosted agent and its versions from the Foundry project (needs the Foundry User role).</summary>
public sealed class FoundryAgentCatalog(FoundryProject project) : IAgentCatalog
{
    public async Task<AgentRecordInfo> GetAgentAsync(string agentName, CancellationToken cancellationToken)
    {
        ProjectsAgentRecord agent = await project.Client.AgentAdministrationClient.GetAgentAsync(agentName, cancellationToken).ConfigureAwait(false);
        var rules = agent.AgentEndpoint?.VersionSelector?.VersionSelectionRules ?? [];
        return new AgentRecordInfo(
            agent.State.ToString(),
            agent.GetLatestVersion().Version,
            [.. rules.Select(rule => new TrafficRule(rule.AgentVersion, (rule as FixedRatioVersionSelectionRule)?.TrafficPercentage))]);
    }

    public async Task<AgentVersionInfo> GetVersionAsync(string agentName, string version, CancellationToken cancellationToken)
    {
        ProjectsAgentVersion details = await project.Client.AgentAdministrationClient.GetAgentVersionAsync(agentName, version, cancellationToken).ConfigureAwait(false);
        return new AgentVersionInfo(
            details.Status?.ToString(),
            Copy(details.Metadata),
            Copy((details.Definition as HostedAgentDefinition)?.EnvironmentVariables));
    }

    private static Dictionary<string, string> Copy(IDictionary<string, string>? values) =>
        values is null ? [] : new Dictionary<string, string>(values, StringComparer.Ordinal);
}
