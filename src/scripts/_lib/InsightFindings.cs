// Agent Insights findings for src/scripts/run-agent-insights.cs: `#:include _lib/InsightFindings.cs` with the
// ContosoTravel.Agent.Tools `#:project` directive (for PythonJson).
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Scripts;

/// <summary>
/// The pure parts of <c>run-agent-insights.cs</c>, a port of <c>src/scripts/run_agent_insights.py</c>: which runs are
/// still active, the lines printed for runs and insights, and the findings file that step 06 reads.
/// </summary>
public static class InsightFindings
{
    private static readonly HashSet<string> ActiveStatuses = ["queued", "not_started", "in_progress", "running"];
    private static readonly HashSet<string> DroppedKeys = ["linked_traces", "evidence", "created_at", "updated_at"];

    /// <summary>The run status in lower case (Python's <c>str(status).lower()</c>, so a missing status is <c>none</c>).</summary>
    public static string Status(JsonObject run)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Str(run["status"]).ToLowerInvariant();
    }

    /// <summary>True while a run is queued or running; a monitor runs one at a time.</summary>
    public static bool IsActive(JsonObject run) => ActiveStatuses.Contains(Status(run));

    /// <summary>
    /// Python's <c>without_ids</c>: a copy without <c>id</c>, keys ending in <c>_id</c> or <c>_ids</c>,
    /// <c>linked_traces</c>, <c>evidence</c>, <c>created_at</c>, and <c>updated_at</c>, at every level, so a finding
    /// describes the problem without pointing at one environment.
    /// </summary>
    public static JsonNode? WithoutIds(JsonNode? value) => value switch
    {
        JsonObject obj => new JsonObject(obj
            .Where(pair => pair.Key != "id"
                && !pair.Key.EndsWith("_id", StringComparison.Ordinal)
                && !pair.Key.EndsWith("_ids", StringComparison.Ordinal)
                && !DroppedKeys.Contains(pair.Key))
            .Select(pair => KeyValuePair.Create(pair.Key, WithoutIds(pair.Value)))),
        JsonArray array => new JsonArray([.. array.Select(WithoutIds)]),
        _ => value?.DeepClone(),
    };

    /// <summary>The findings file: <c>json.dumps([without_ids(insight) ...], indent=2) + "\n"</c>.</summary>
    public static string FileText(IEnumerable<JsonObject> insights)
    {
        ArgumentNullException.ThrowIfNull(insights);
        return PythonJson.Dumps(new JsonArray([.. insights.Select(insight => WithoutIds(insight))]), indent: 2) + "\n";
    }

    /// <summary>One recent run: <c>- {id}: status={status} model={model_deployment_name} error={error.code or none}</c>.</summary>
    public static string RunLine(JsonObject run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var error = run["error"] is JsonObject { Count: > 0 } details && IsTruthy(details["code"]) ? Str(details["code"]) : "none";
        return $"- {Str(run["id"])}: status={Str(run["status"])} model={Str(run["model_deployment_name"])} error={error}";
    }

    /// <summary>One insight: <c>- {id}: severity={severity} status={status} traces={trace_count} title={title}</c>.</summary>
    public static string InsightLine(JsonObject insight)
    {
        ArgumentNullException.ThrowIfNull(insight);
        return $"- {Str(insight["id"])}: severity={Str(insight["severity"])} status={Str(insight["status"])} traces={Str(insight["trace_count"])} title={Str(insight["title"])}";
    }

    /// <summary>The counts of a succeeded run's <c>result</c>: traces in the window and analyzed, insights created, updated, and reopened, and tokens.</summary>
    public static IEnumerable<string> ResultLines(JsonObject run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var result = run["result"] as JsonObject;
        yield return $"Traces in window: {Str(result?["traces_in_window"])}";
        yield return $"Traces analyzed: {Str(result?["traces_analyzed"])}";
        yield return $"Insights created: {Str(result?["insights_created"])}";
        yield return $"Insights updated: {Str(result?["insights_updated"])}";
        yield return $"Insights reopened: {Str(result?["insights_reopened"])}";
        yield return $"Total tokens: {Str(result?["token_usage"]?["total_tokens"])}";
    }

    /// <summary>The run as Python printed it on failure: <c>json.dumps(run, indent=2)</c>.</summary>
    public static string Dump(JsonObject run) => PythonJson.Dumps(run, indent: 2);

    // Python's str() of a value read from service JSON: None, True/False, the text of a string, or the JSON number.
    private static string Str(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => PythonJson.Dumps(value),
        },
        _ => PythonJson.Dumps(node),
    };

    private static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonObject obj => obj.Count > 0,
        JsonArray array => array.Count > 0,
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => PythonJson.Dumps(value) is not ("0" or "0.0" or "-0.0"),
            _ => false,
        },
        _ => false,
    };
}
