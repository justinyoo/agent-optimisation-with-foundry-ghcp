using Azure.Core;
using ContosoTravel.Agent.Tools.Optimization;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// What the hosted agent starts with, resolved and checked in the order and with the messages of <c>main()</c> in the
/// Python agent's <c>main.py</c>.
/// </summary>
/// <param name="ProjectEndpoint">The Foundry project endpoint: <c>FOUNDRY_PROJECT_ENDPOINT</c>, else <c>AZURE_AI_PROJECT_ENDPOINT</c>.</param>
/// <param name="Model">The model deployment: the configuration's model, else <c>AZURE_AI_MODEL_DEPLOYMENT_NAME</c>.</param>
/// <param name="Instructions">The configuration's composed instructions.</param>
/// <param name="Configuration">The active configuration.</param>
/// <param name="Version">The platform's <c>FOUNDRY_AGENT_VERSION</c>, or <c>local</c> outside the platform.</param>
/// <param name="Toolset">The tools of this version: <c>CONTOSO_TOOLSET</c>, toolset 1 when unset.</param>
public sealed record AgentSettings(string ProjectEndpoint, string Model, string Instructions, AgentConfiguration Configuration, string Version, Toolset Toolset = Toolset.Original)
{
    /// <summary>The SHA-256 of <see cref="Instructions"/>; the agent logs its first 12 characters as <c>instruction_sha</c>.</summary>
    public string InstructionSha => AgentConfiguration.Sha256(Instructions);

    /// <summary>Resolves the settings from the process environment.</summary>
    /// <inheritdoc cref="LoadAsync(Func{string, string?}, TokenCredential?, CancellationToken)"/>
    public static Task<AgentSettings> LoadAsync(TokenCredential? credential = null, CancellationToken cancellationToken = default) =>
        LoadAsync(Environment.GetEnvironmentVariable, credential, cancellationToken);

    /// <summary>Resolves the settings from <paramref name="environment"/>.</summary>
    /// <param name="environment">Looks up an environment variable; returns null when it is not set.</param>
    /// <param name="credential">The credential for the optimization resolver API, when a candidate is resolved there.</param>
    /// <param name="cancellationToken">Cancels the resolver API call.</param>
    /// <exception cref="InvalidOperationException">
    /// No project endpoint, no configuration, no instructions, no model deployment, or an unknown toolset: the agent
    /// cannot start.
    /// </exception>
    public static async Task<AgentSettings> LoadAsync(
        Func<string, string?> environment,
        TokenCredential? credential = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // Python reads these with os.getenv(...) or ..., so an empty value counts as unset.
        var projectEndpoint = Value("FOUNDRY_PROJECT_ENDPOINT") ?? Value("AZURE_AI_PROJECT_ENDPOINT")
            ?? throw new InvalidOperationException("Set FOUNDRY_PROJECT_ENDPOINT or AZURE_AI_PROJECT_ENDPOINT.");
        var toolset = Toolsets.Parse(environment(Toolsets.Variable));
        var configuration = await AgentConfigurationLoader.LoadAsync(environment, credential, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException(AgentConfigurationLoader.NotFoundMessage);
        var instructions = AgentConfigurationLoader.ComposeRequiredInstructions(configuration);
        var model = (string.IsNullOrEmpty(configuration.Model) ? null : configuration.Model) ?? Value("AZURE_AI_MODEL_DEPLOYMENT_NAME")
            ?? throw new InvalidOperationException("The active config must specify a model deployment.");
        return new AgentSettings(projectEndpoint, model, instructions, configuration, environment("FOUNDRY_AGENT_VERSION") ?? "local", toolset);

        string? Value(string name) => environment(name) is { Length: > 0 } value ? value : null;
    }
}
