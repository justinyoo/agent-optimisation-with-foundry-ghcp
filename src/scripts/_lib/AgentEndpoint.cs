// Hosted agent details for the file-based apps in src/scripts: `#:include _lib/AgentEndpoint.cs`.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>Reads a hosted agent object (<c>GET {project}/agents/{name}?api-version=v1</c>).</summary>
public static class AgentEndpoint
{
    /// <summary>The <c>version_selector</c> value Foundry uses for "always use the latest version".</summary>
    public const string Latest = "@latest";

    /// <summary>The latest version number, or null.</summary>
    public static string? LatestVersion(JsonObject agent) => Text(agent["versions"]?["latest"]?["version"]);

    /// <summary>The latest version's status (for example <c>active</c>), or null.</summary>
    public static string? LatestStatus(JsonObject agent) => Text(agent["versions"]?["latest"]?["status"]);

    /// <summary>
    /// The version the agent endpoint (and so the portal) serves: the version of the selection rule that sends it all
    /// traffic, or the latest version when that rule is <c>@latest</c> or no rule does. <c>Selector</c> is the rule's
    /// value, or null when there is no such rule.
    /// </summary>
    /// <remarks>The same rule as <c>switch-agent-version.py</c> and the portal's <c>/api/health</c>.</remarks>
    public static (string? Version, string? Selector) LiveVersion(JsonObject agent)
    {
        ArgumentNullException.ThrowIfNull(agent);
        var rules = agent["agent_endpoint"]?["version_selector"]?["version_selection_rules"] as JsonArray ?? [];
        foreach (var rule in rules.OfType<JsonObject>())
        {
            if (rule["traffic_percentage"] is JsonValue traffic && traffic.GetValueKind() == JsonValueKind.Number && traffic.GetValue<double>() == 100)
            {
                var selected = Text(rule["agent_version"]);
                return (selected is null or Latest ? LatestVersion(agent) : selected, selected);
            }
        }

        return (LatestVersion(agent), null);
    }

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => value.GetValue<double>().ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
