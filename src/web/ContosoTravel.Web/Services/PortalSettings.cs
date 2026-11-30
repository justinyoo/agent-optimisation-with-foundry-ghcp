using ContosoTravel.Web.Core;

namespace ContosoTravel.Web.Services;

/// <summary>
/// Where the portal finds Foundry, the hosted agent, the fixtures and the sample prompts, and what it reports when an
/// agent version does not record its model, configuration or instruction SHA. An empty setting counts as unset.
/// </summary>
public sealed class PortalSettings
{
    public PortalSettings(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        string? Value(string name) => configuration[name] is { Length: > 0 } value ? value : null;

        ProjectEndpoint = Value("FOUNDRY_PROJECT_ENDPOINT") ?? Value("AZURE_AI_PROJECT_ENDPOINT");
        AgentName = Value("CONTOSO_AGENT_NAME") ?? "contoso-travel";
        FixturesDirectory = Value("CONTOSO_FIXTURES_DIR") ?? FindNearApp("fixtures", Path.Combine("data", "fixtures"));
        PromptsFile = Value("CONTOSO_PORTAL_PROMPTS_FILE") ?? FindNearApp("portal-prompts.json", Path.Combine("data", "portal-prompts.json"));
        RuntimeDefaults = new RuntimeDefaults(
            AgentName,
            Value("CONTOSO_MODEL_DEPLOYMENT") ?? "unknown",
            Value("CONTOSO_CONFIGURATION") ?? "baseline",
            Value("CONTOSO_INSTRUCTION_SHA") ?? "unknown");
    }

    /// <summary><c>FOUNDRY_PROJECT_ENDPOINT</c>, else <c>AZURE_AI_PROJECT_ENDPOINT</c>.</summary>
    public string? ProjectEndpoint { get; }

    /// <summary><c>CONTOSO_AGENT_NAME</c>, else <c>contoso-travel</c>.</summary>
    public string AgentName { get; }

    /// <summary><c>CONTOSO_FIXTURES_DIR</c>, else <c>fixtures/</c> next to the app, else the repository's <c>data/fixtures</c>.</summary>
    public string FixturesDirectory { get; }

    /// <summary>The receipt images the portal serves at <c>/receipts/{id}.png</c>.</summary>
    public string ReceiptsDirectory => Path.Combine(FixturesDirectory, "receipts");

    /// <summary>
    /// <c>CONTOSO_PORTAL_PROMPTS_FILE</c>, else <c>portal-prompts.json</c> next to the app, else the repository's
    /// <c>data/portal-prompts.json</c>.
    /// </summary>
    public string PromptsFile { get; }

    /// <summary>The fallbacks of the runtime lookup: <c>CONTOSO_MODEL_DEPLOYMENT</c>, <c>CONTOSO_CONFIGURATION</c>, <c>CONTOSO_INSTRUCTION_SHA</c>.</summary>
    public RuntimeDefaults RuntimeDefaults { get; }

    // The build copies the data next to the app (bin/ locally, /app in the image); a source checkout works too.
    private static string FindNearApp(string published, string inRepository)
    {
        var nextToApp = Path.Combine(AppContext.BaseDirectory, published);
        if (Path.Exists(nextToApp))
        {
            return nextToApp;
        }

        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, inRepository);
            if (Path.Exists(candidate))
            {
                return candidate;
            }
        }

        return nextToApp;
    }
}
