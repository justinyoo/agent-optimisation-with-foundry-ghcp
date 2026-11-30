using Azure.AI.Extensions.OpenAI;
using Azure.AI.Projects;
using Azure.Core;

namespace ContosoTravel.Web.Services;

/// <summary>
/// One <see cref="AIProjectClient"/> for the app, created on first use. Creating it fetches no token, so startup never
/// waits for the managed identity (its first token can take 20 s in a new container).
/// </summary>
public sealed class FoundryProject
{
    // A review runs many tool calls and model turns; the default 100 s network timeout is too short for the longest
    // scenarios. The OpenAI Python client that the Python portal used waits up to 600 s.
    private static readonly TimeSpan AgentTimeout = TimeSpan.FromMinutes(5);

    private readonly Lazy<AIProjectClient> _client;
    private readonly Lazy<ProjectResponsesClient> _agentResponses;

    public FoundryProject(PortalSettings settings, TokenCredential credential)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(credential);

        _client = new(() => new AIProjectClient(
            new Uri(settings.ProjectEndpoint ?? throw new InvalidOperationException("Set FOUNDRY_PROJECT_ENDPOINT or AZURE_AI_PROJECT_ENDPOINT.")),
            credential));

        // Python's project_client.get_openai_client(agent_name=...) targets the same endpoint,
        // {project}/agents/{name}/endpoint/protocols/openai, whose version selector picks the agent version.
        // Hosted agents reject the project-level Responses API with an agent reference (HTTP 400).
        _agentResponses = new(() => Client.ProjectOpenAIClient.GetProjectResponsesClientForAgentEndpoint(
            settings.AgentName,
            options: new ProjectOpenAIClientOptions { NetworkTimeout = AgentTimeout }));
    }

    /// <summary>The project client.</summary>
    /// <exception cref="InvalidOperationException">No project endpoint is set.</exception>
    public AIProjectClient Client => _client.Value;

    /// <summary>The Responses client for the hosted agent's endpoint.</summary>
    /// <exception cref="InvalidOperationException">No project endpoint is set.</exception>
    public ProjectResponsesClient AgentResponses => _agentResponses.Value;
}
