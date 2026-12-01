// Scorecard drafting for src/scripts/build-scorecard.cs: `#:include _lib/ScorecardDraft.cs` next to
// _common/ConsoleOutput.cs, with the ContosoTravel.Shared and ContosoTravel.Agent.Tools `#:project` directives.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>
/// The pure parts of <c>build-scorecard.cs</c>, a port of <c>src/scripts/build_scorecard.py</c>: the guidance checks,
/// the prompt source the rubric is drafted from, the v1 trace window, which existing version is reused, and the
/// operation ID of the draft request.
/// </summary>
public static class ScorecardDraft
{
    /// <summary>The hosted agent whose v1 traces and tools the scorecard is drafted from.</summary>
    public const string AgentName = "contoso-travel";

    /// <summary>The dataset version that <c>src/agent/eval.yaml</c> pins.</summary>
    public const string DatasetVersion = "1";

    private static readonly string[] RequiredGuidance = ["name", "description", "suggested_dimensions", "must_never", "allow"];

    /// <summary>The question sets uploaded as datasets, in upload order: <c>(set, dataset name)</c>.</summary>
    public static IReadOnlyList<(string Set, string Dataset)> Datasets { get; } =
        [("testing", "contoso-travel-testing"), ("exploring", "contoso-travel-exploring")];

    /// <summary>The dataset name of a question set.</summary>
    public static string DatasetName(string set) => Datasets.First(pair => pair.Set == set).Dataset;

    /// <summary>Python's <c>load_guidance</c> checks: every required key is set, and <c>pass_threshold</c> matches the locked scorecard's 0.7.</summary>
    /// <exception cref="ScriptException">A check failed.</exception>
    public static JsonObject CheckGuidance(JsonNode? guidance)
    {
        var json = guidance as JsonObject ?? throw new ScriptException("scorecard guidance must be a JSON object");
        foreach (var key in RequiredGuidance)
        {
            if (!IsTruthy(json[key]))
            {
                throw new ScriptException($"scorecard guidance is missing {key}");
            }
        }

        if (json["pass_threshold"] is not JsonValue threshold || threshold.GetValueKind() != JsonValueKind.Number || PythonJson.Dumps(threshold) != "0.7")
        {
            throw new ScriptException("scorecard pass_threshold must stay 0.7, the locked scorecard's");
        }

        return json;
    }

    /// <summary>Python's <c>brief</c>: the parts of an Insights finding that help draft the rubric.</summary>
    public static JsonObject Brief(JsonObject finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        var details = finding["details"] as JsonObject;
        var actions = details?["recommended_actions"] as JsonObject;
        var traces = details?["highlighted_traces"] as JsonArray;
        return new JsonObject
        {
            ["title"] = finding["title"]?.DeepClone(),
            ["severity"] = finding["severity"]?.DeepClone(),
            ["traces"] = finding["trace_count"]?.DeepClone(),
            ["description"] = finding["description"]?.DeepClone(),
            ["proposed_fix"] = actions?["proposed_fix"]?.DeepClone(),
            ["examples"] = new JsonArray([.. (traces ?? []).Take(3).Select(trace => (trace as JsonObject)?["summary"]?.DeepClone())]),
        };
    }

    /// <summary>
    /// Python's <c>generation_prompt</c>, character for character: the task, the guidance and the findings as
    /// <c>json.dumps(..., indent=2)</c>, the v1 instructions, and the travel policy, separated by blank lines.
    /// </summary>
    /// <param name="guidance">The checked guidance.</param>
    /// <param name="findings">The saved Insights findings; an empty list says "None saved.".</param>
    /// <param name="instructions">The v1 instructions as Python's <c>read_text</c> returns them (see <see cref="ReadText"/>).</param>
    /// <param name="policy">The travel policy, read the same way.</param>
    public static string GenerationPrompt(JsonObject guidance, JsonArray findings, string instructions, string policy)
    {
        ArgumentNullException.ThrowIfNull(guidance);
        ArgumentNullException.ThrowIfNull(findings);
        var briefs = new JsonArray([.. findings.OfType<JsonObject>().Select(finding => (JsonNode?)Brief(finding))]);
        string[] sections =
        [
            "Draft a rubric evaluator for the Contoso Travel Concierge. Base the dimensions on what the "
                + "v1 traces actually show, use the guidance as a starting point, and keep cost and latency out "
                + "of the quality score.",
            "## Guidance\n" + PythonJson.Dumps(guidance, indent: 2),
            "## Insights findings from v1\n" + (findings.Count > 0 ? PythonJson.Dumps(briefs, indent: 2) : "None saved."),
            "## Agent instructions (v1)\n" + instructions,
            "## Contoso travel policy\n" + policy,
        ];
        return string.Join("\n\n", sections);
    }

    /// <summary>Python's <c>Path.read_text(encoding="utf-8")</c>: CRLF and lone CR become LF, and a byte order mark stays.</summary>
    public static string ReadText(string path) =>
        Encoding.UTF8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>
    /// The v1 trace window from step 04's <c>exploring-v1-latest.json</c>: from 5 minutes before <c>started_at</c>
    /// to 15 minutes after <c>finished_at</c> (or <c>started_at</c> while the run had not finished).
    /// </summary>
    /// <exception cref="ScriptException">The window has no readable <c>started_at</c>.</exception>
    public static (DateTimeOffset Start, DateTimeOffset End) TraceWindow(JsonNode? window)
    {
        var started = Time(window?["started_at"]) ?? throw new ScriptException("exploring-v1-latest.json has no started_at time.");
        var finished = Time(window?["finished_at"]) ?? started;
        return (started.AddMinutes(-5), finished.AddMinutes(15));
    }

    /// <summary>Python's <c>datetime.isoformat()</c> of an aware time, such as <c>2026-11-30T10:06:30+00:00</c>.</summary>
    public static string Iso(DateTimeOffset value) => value.ToString(
        value.Ticks % TimeSpan.TicksPerSecond == 0 ? "yyyy-MM-dd'T'HH:mm:sszzz" : "yyyy-MM-dd'T'HH:mm:ss.ffffffzzz",
        CultureInfo.InvariantCulture);

    /// <summary>The evaluator version to reuse: the highest integer <c>version</c> (the first one on a tie), or null when there is none.</summary>
    public static JsonObject? LatestVersion(IEnumerable<JsonObject> versions)
    {
        ArgumentNullException.ThrowIfNull(versions);
        JsonObject? latest = null;
        var highest = long.MinValue;
        foreach (var version in versions)
        {
            var number = long.TryParse(Text(version["version"]) ?? "0", NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
            if (latest is null || number > highest)
            {
                (latest, highest) = (version, number);
            }
        }

        return latest;
    }

    /// <summary>
    /// The Operation-Id of the draft request: <c>ct-scorecard-</c> and the first 24 hex digits of the SHA-256 of the
    /// whole request (sources with the prompt text and trace window, model, and evaluator names) in canonical JSON.
    /// </summary>
    /// <remarks>
    /// Foundry treats the ID as an idempotency key: the same ID with the same request returns the original job, and the
    /// same ID with a different request fails with 409. Python hashed only the guidance file, so a draft after the
    /// findings, instructions, or policy changed hit 409; hashing the request gives a new ID exactly when the inputs differ.
    /// </remarks>
    public static string OperationId(JsonNode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var canonical = PythonJson.Dumps(request, sortKeys: true, itemSeparator: ",", keySeparator: ":");
        return "ct-scorecard-" + TextHash.Sha256(canonical)[..24];
    }

    private static DateTimeOffset? Time(JsonNode? node) =>
        Text(node) is { Length: > 0 } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value) ? value : null;

    private static string? Text(JsonNode? node) => node switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => value.ToJsonString(),
        _ => null,
    };

    // Python's `not value`: missing, null, false, 0, "", [], and {} all count as missing.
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
