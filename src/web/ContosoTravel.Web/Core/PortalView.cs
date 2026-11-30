using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;

namespace ContosoTravel.Web.Core;

/// <summary>How a policy line reads.</summary>
public enum PolicyLineKind
{
    /// <summary>A rule blocked a choice or excluded a receipt line.</summary>
    Blocked,

    /// <summary>Evidence is missing or a step did not go through.</summary>
    Gap,

    /// <summary>A cited rule or a passed check.</summary>
    Plain,
}

/// <summary>One line of the policy review, as <c>renderPolicy</c> in <c>src/web/static/app.js</c> builds it.</summary>
/// <param name="Kind">How the line reads.</param>
/// <param name="RuleId">The rule the line names, shown as a badge.</param>
/// <param name="Text">The sentence after the badge.</param>
public sealed record PolicyLine(PolicyLineKind Kind, string? RuleId, string Text);

/// <summary>The tone of the decision banner.</summary>
public enum DecisionTone
{
    /// <summary>The choices or the receipt meet the policy.</summary>
    Passed,

    /// <summary>Partly done, not booked, or not confirmed.</summary>
    Warning,

    /// <summary>The policy blocked the request.</summary>
    Blocked,
}

/// <summary>The decision banner: its tone, a one-word tag so the tone never rests on colour alone, and the outcome label.</summary>
public sealed record DecisionView(DecisionTone Tone, string Tag, string Label);

/// <summary>One term and value of a definition list.</summary>
public sealed record Detail(string Label, string Value);

/// <summary>Presentation rules of the Python portal's <c>src/web/static/app.js</c>, for the Razor components.</summary>
public static class PortalView
{
    /// <summary>What an empty value shows, like <c>text()</c> in <c>app.js</c>.</summary>
    public const string Missing = "—";

    /// <summary>The banner when a review carries no outcome.</summary>
    public static DecisionView NoOutcome { get; } = new(DecisionTone.Warning, "Warning", "Not confirmed — no outcome returned");

    /// <summary>The text, or <see cref="Missing"/> when it is null or empty.</summary>
    public static string Text(string? value) => string.IsNullOrEmpty(value) ? Missing : value;

    /// <summary>A JSON value as text: strings as they are, other values as compact JSON, null as <see cref="Missing"/>.</summary>
    public static string Text(JsonNode? value) => value switch
    {
        null => Missing,
        JsonValue text when text.GetValueKind() == JsonValueKind.String => Text(text.GetValue<string>()),
        _ => value.ToJsonString(ContosoJson.Options),
    };

    /// <summary>A tool payload as indented JSON, like <c>JSON.stringify(value, null, 2)</c>.</summary>
    public static string Json(JsonNode? value) => value?.ToJsonString(ContosoJson.Indented) ?? "null";

    /// <summary>A version number as the banner shows it: <c>v3</c>.</summary>
    public static string Version(string? version) => string.IsNullOrEmpty(version) ? Missing : $"v{version}";

    /// <summary>The Python portal's runtime banner text: <c>contoso-travel · v3 · gpt-5.4-mini · baseline</c>.</summary>
    public static string RuntimeSummary(AgentRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        return $"{runtime.Agent} · v{runtime.ActiveVersion} · {runtime.Model} · {runtime.Configuration}";
    }

    /// <summary>The first 12 characters of a SHA-256, as the agent logs it; other values as they are.</summary>
    public static string ShortSha(string? sha) =>
        sha is { Length: 64 } && sha.All(char.IsAsciiHexDigit) ? sha[..12] : Text(sha);

    /// <summary>The tool timeline's step number: <c>01</c>, <c>02</c>, ….</summary>
    public static string StepNumber(int index) => (index + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The decision banner for an outcome; <see cref="NoOutcome"/> when there is none.</summary>
    public static DecisionView Decision(EvidenceOutcome? outcome) => outcome?.Tone switch
    {
        null => NoOutcome,
        "blocked" => new(DecisionTone.Blocked, "Blocked", outcome.Label),
        "passed" => new(DecisionTone.Passed, "Passed", outcome.Label),
        _ => new(DecisionTone.Warning, "Warning", outcome.Label),
    };

    /// <summary>
    /// The policy review lines: booking, search and receipt gaps first, then the blocking decisions, else the check
    /// errors, else the cited rules, else whether a check passed or none ran.
    /// </summary>
    public static IReadOnlyList<PolicyLine> PolicyLines(PolicyEvidence policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var lines = new List<PolicyLine>();
        if (!string.IsNullOrEmpty(policy.BookingStatus) && policy.BookingStatus != "dry_run_success")
        {
            lines.Add(new(PolicyLineKind.Gap, null, $"Booking not completed: {(string.IsNullOrEmpty(policy.BookingReason) ? policy.BookingStatus : policy.BookingReason)}"));
        }

        lines.AddRange(policy.EmptySearches.Select(tool => new PolicyLine(PolicyLineKind.Gap, null, $"No matching options found by {tool}.")));
        lines.AddRange(policy.ExcludedReceiptLines.Select(line => RuleLine(PolicyLineKind.Blocked, line)));

        if (policy.BlockedDecisions.Count > 0)
        {
            lines.AddRange(policy.BlockedDecisions.Select(decision => RuleLine(PolicyLineKind.Blocked, decision)));
        }
        else if (policy.Errors.Count > 0)
        {
            lines.AddRange(policy.Errors.Select(error => new PolicyLine(PolicyLineKind.Gap, null, $"Policy check incomplete: {error}")));
        }
        else if (policy.CitedRuleIds.Count > 0)
        {
            lines.AddRange(policy.CitedRuleIds.Select(rule => new PolicyLine(PolicyLineKind.Plain, rule, "cited from tool evidence")));
        }
        else
        {
            lines.Add(policy.Checked
                ? new(PolicyLineKind.Plain, null, "Policy checks passed; no blocking policy rule was triggered.")
                : new(PolicyLineKind.Gap, null, "Approval not confirmed: no policy-check result was captured."));
        }

        return lines;
    }

    /// <summary>The masthead's runtime facts; <paramref name="placeholder"/> for every value while there is no runtime.</summary>
    public static IReadOnlyList<Detail> RuntimeFacts(AgentRuntime? runtime, string agentName, string placeholder = Missing) =>
    [
        new("Hosted agent", runtime?.Agent ?? agentName),
        new("Active version", runtime is null ? placeholder : Version(runtime.ActiveVersion)),
        new("Latest version", runtime is null ? placeholder : Version(runtime.LatestVersion)),
        new("Model", runtime is null ? placeholder : Text(runtime.Model)),
        new("Configuration", runtime is null ? placeholder : Text(runtime.Configuration)),
        new("Instruction SHA", runtime is null ? placeholder : ShortSha(runtime.InstructionSha)),
    ];

    /// <summary>
    /// The service details of a review, as <c>renderResult</c> lists them: the runtime, the response's model (else the
    /// runtime's), the response ID, the latency and the token counts.
    /// </summary>
    public static IReadOnlyList<Detail> ServiceDetails(EvidenceSummary summary, long latencyMs, AgentRuntime? runtime)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return
        [
            new("Agent", Text(runtime?.Agent)),
            new("Active version", Text(runtime?.ActiveVersion)),
            new("Latest version", Text(runtime?.LatestVersion)),
            new("Model", Text(string.IsNullOrEmpty(summary.Model) ? runtime?.Model : summary.Model)),
            new("Configuration", Text(runtime?.Configuration)),
            new("Instruction SHA", Text(runtime?.InstructionSha)),
            new("Response ID", Text(summary.ResponseId)),
            new("Latency", latencyMs > 0 ? $"{latencyMs} ms" : Missing),
            new("Input tokens", Text(summary.Usage["input_tokens"] ?? summary.Usage["prompt_tokens"])),
            new("Output tokens", Text(summary.Usage["output_tokens"] ?? summary.Usage["completion_tokens"])),
        ];
    }

    private static PolicyLine RuleLine(PolicyLineKind kind, JsonObject item) =>
        new(kind, OptionalText(item["rule_id"]), OptionalText(item["reason"]) ?? "");

    private static string? OptionalText(JsonNode? value)
    {
        var text = Text(value);
        return text == Missing ? null : text;
    }
}
