namespace ContosoTravel.Web.Core;

/// <summary>
/// The hosted agent version that the agent endpoint serves, as <c>/api/health</c> reports it and the masthead and the
/// service details show it.
/// </summary>
/// <param name="Agent">The agent name.</param>
/// <param name="State">The agent's state, such as <c>enabled</c>.</param>
/// <param name="ActiveVersion">The version that gets all endpoint traffic (<c>@latest</c> resolved).</param>
/// <param name="LatestVersion">The newest version.</param>
/// <param name="VersionStatus">The active version's status, such as <c>active</c>.</param>
/// <param name="Model">The active version's model deployment.</param>
/// <param name="Configuration">The active version's agent configuration, such as <c>baseline</c>.</param>
/// <param name="InstructionSha">The SHA-256 of the active version's instructions.</param>
public sealed record AgentRuntime(
    string Agent,
    string? State,
    string ActiveVersion,
    string LatestVersion,
    string? VersionStatus,
    string Model,
    string Configuration,
    string InstructionSha);

/// <summary>The agent name and the values the portal reports when an agent version does not record them.</summary>
/// <param name="AgentName"><c>CONTOSO_AGENT_NAME</c>.</param>
/// <param name="Model"><c>CONTOSO_MODEL_DEPLOYMENT</c>, else <c>unknown</c>.</param>
/// <param name="Configuration"><c>CONTOSO_CONFIGURATION</c>, else <c>baseline</c>.</param>
/// <param name="InstructionSha"><c>CONTOSO_INSTRUCTION_SHA</c>, else <c>unknown</c>.</param>
public sealed record RuntimeDefaults(string AgentName, string Model, string Configuration, string InstructionSha);

/// <summary>An agent as the Foundry agent API returns it, reduced to what the portal reads.</summary>
/// <param name="State">The agent's state.</param>
/// <param name="LatestVersion">The newest version.</param>
/// <param name="TrafficRules">The rules of the agent endpoint's version selector, in order.</param>
public sealed record AgentRecordInfo(string? State, string LatestVersion, IReadOnlyList<TrafficRule> TrafficRules);

/// <summary>One rule of the agent endpoint's version selector.</summary>
/// <param name="AgentVersion">A version number or <c>@latest</c>.</param>
/// <param name="TrafficPercentage">The share of traffic, when the rule has one.</param>
public sealed record TrafficRule(string? AgentVersion, int? TrafficPercentage);

/// <summary>An agent version as the Foundry agent API returns it, reduced to what the portal reads.</summary>
/// <param name="Status">The version's status.</param>
/// <param name="Metadata">The version's metadata.</param>
/// <param name="EnvironmentVariables">The hosted container's environment variables.</param>
public sealed record AgentVersionInfo(
    string? Status,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyDictionary<string, string> EnvironmentVariables);

/// <summary>Reads a hosted agent and its versions; the app reads them from the Foundry project.</summary>
public interface IAgentCatalog
{
    /// <summary>The agent with its latest version and the endpoint's version selector.</summary>
    Task<AgentRecordInfo> GetAgentAsync(string agentName, CancellationToken cancellationToken);

    /// <summary>One version of the agent.</summary>
    Task<AgentVersionInfo> GetVersionAsync(string agentName, string version, CancellationToken cancellationToken);
}

/// <summary>
/// Port of <c>_active_agent_details</c> in <c>src/web/main.py</c>: the version that gets all traffic on the agent
/// endpoint, its status, and the model, configuration and instruction SHA from the version's metadata, then its
/// environment variables, then the portal's own settings.
/// </summary>
public static class AgentRuntimeResolver
{
    /// <summary>The version selector's name for the newest version.</summary>
    public const string LatestSelector = "@latest";

    /// <summary>
    /// The version of the first rule that sends 100 % of the traffic, with <c>@latest</c> resolved; the latest version
    /// when no rule does.
    /// </summary>
    public static string ActiveVersion(string latestVersion, IEnumerable<TrafficRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var selected = rules.FirstOrDefault(rule => rule.TrafficPercentage == 100);
        return selected?.AgentVersion is { } version && version != LatestSelector ? version : latestVersion;
    }

    /// <summary>Looks up the agent, then its active version.</summary>
    public static async Task<AgentRuntime> ResolveAsync(IAgentCatalog catalog, RuntimeDefaults defaults, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(defaults);

        var agent = await catalog.GetAgentAsync(defaults.AgentName, cancellationToken).ConfigureAwait(false);
        var activeVersion = ActiveVersion(agent.LatestVersion, agent.TrafficRules);
        var version = await catalog.GetVersionAsync(defaults.AgentName, activeVersion, cancellationToken).ConfigureAwait(false);

        // An empty value counts as unset, as in the agent's own settings: an unset azd variable that a deployment
        // passed on as "" falls through to the portal's settings instead of reporting an empty value.
        string Pick(string metadataKey, string environmentKey, string fallback) =>
            version.Metadata.GetValueOrDefault(metadataKey) is { Length: > 0 } fromMetadata ? fromMetadata
            : version.EnvironmentVariables.GetValueOrDefault(environmentKey) is { Length: > 0 } fromEnvironment ? fromEnvironment
            : fallback;

        return new AgentRuntime(
            defaults.AgentName,
            agent.State,
            activeVersion,
            agent.LatestVersion,
            version.Status,
            Pick("model", "AZURE_AI_MODEL_DEPLOYMENT_NAME", defaults.Model),
            Pick("configuration", "CONTOSO_CONFIGURATION", defaults.Configuration),
            Pick("instruction_sha", "CONTOSO_INSTRUCTION_SHA", defaults.InstructionSha));
    }
}

/// <summary>The runtime shown with the page or a review, or the error that kept the portal from reading it.</summary>
/// <param name="Runtime">The runtime, or null when the lookup failed.</param>
/// <param name="Error">Why the lookup failed.</param>
public sealed record RuntimeLookup(AgentRuntime? Runtime, Exception? Error);

/// <summary>
/// The agent runtime with a short cache, so the page and the reviews do not cost two agent API calls each.
/// <c>/api/health</c> and every page load read it fresh, so a version switch shows on the next page load.
/// </summary>
public sealed class AgentRuntimeService(IAgentCatalog catalog, RuntimeDefaults defaults, TimeProvider timeProvider)
{
    private readonly SemaphoreSlim _lookup = new(1, 1);
    private volatile CacheEntry? _cached;

    /// <summary>How long a lookup is reused.</summary>
    public static TimeSpan CacheDuration { get; } = TimeSpan.FromSeconds(30);

    /// <summary>The agent name from the settings.</summary>
    public string AgentName => defaults.AgentName;

    /// <summary>The runtime, read at most <see cref="CacheDuration"/> ago unless <paramref name="refresh"/> is true.</summary>
    /// <remarks>A failed lookup throws the agent API's exception and keeps the previous value cached.</remarks>
    public async Task<AgentRuntime> GetAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        if (!refresh && Cached() is { } cached)
        {
            return cached;
        }

        await _lookup.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!refresh && Cached() is { } current)
            {
                return current;
            }

            var runtime = await AgentRuntimeResolver.ResolveAsync(catalog, defaults, cancellationToken).ConfigureAwait(false);
            _cached = new CacheEntry(runtime, timeProvider.GetUtcNow());
            return runtime;
        }
        finally
        {
            _lookup.Release();
        }
    }

    /// <summary>Like <see cref="GetAsync"/>, but returns a failed lookup instead of throwing.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<RuntimeLookup> TryGetAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        try
        {
            return new RuntimeLookup(await GetAsync(refresh, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            return new RuntimeLookup(null, exception);
        }
    }

    private AgentRuntime? Cached() =>
        _cached is { } entry && timeProvider.GetUtcNow() - entry.ReadAt < CacheDuration ? entry.Runtime : null;

    private sealed record CacheEntry(AgentRuntime Runtime, DateTimeOffset ReadAt);
}
