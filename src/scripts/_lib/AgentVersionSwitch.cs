// Endpoint version switching for src/scripts/switch-agent-version.cs: `#:include _lib/AgentVersionSwitch.cs` next to
// _lib/AgentEndpoint.cs.
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>
/// The pure parts of <c>switch-agent-version.cs</c>, a port of <c>scripts/switch-agent-version.py</c>: status
/// normalization, when an update is due, and the report it prints. The live version itself comes from
/// <see cref="AgentEndpoint.LiveVersion"/>.
/// </summary>
public static class AgentVersionSwitch
{
    /// <summary>
    /// Python's <c>status_value</c>: the status text in lower case, for a JSON string or an SDK extensible enum
    /// (whose <c>ToString()</c> is the wire value); <c>none</c> when there is no status.
    /// </summary>
    public static string StatusValue(object? status) => (status?.ToString() ?? "None").ToLowerInvariant();

    /// <summary>True when <c>--apply</c> has to move the endpoint: the live version is not the target yet.</summary>
    public static bool NeedsUpdate(bool apply, string? previousVersion, string targetVersion) => apply && previousVersion != targetVersion;

    /// <summary>
    /// The report: <c>{"agent", "previous_version", "target_version", "target_status", "applied"}</c>, plus
    /// <c>verified_version</c> after an update. <c>applied</c> is the <c>--apply</c> flag, as in the Python script.
    /// </summary>
    public static JsonObject Report(string agent, string? previousVersion, string targetVersion, string targetStatus, bool applied, string? verifiedVersion = null)
    {
        var report = new JsonObject
        {
            ["agent"] = agent,
            ["previous_version"] = previousVersion,
            ["target_version"] = targetVersion,
            ["target_status"] = targetStatus,
            ["applied"] = applied,
        };
        if (verifiedVersion is not null)
        {
            report["verified_version"] = verifiedVersion;
        }

        return report;
    }
}
