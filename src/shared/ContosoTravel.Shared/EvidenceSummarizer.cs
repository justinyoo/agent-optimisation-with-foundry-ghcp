using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Shared;

/// <summary>
/// Turns a Responses API payload into tool evidence and a plain-language outcome. The Travel Concierge Portal and the
/// question runner share it, so both describe the same response the same way.
/// </summary>
/// <remarks>
/// <para>
/// A port of <c>summarize_response</c> in <c>src/web/evidence.py</c> with the same rules and wording. The payload is
/// the raw response object: the portal's <c>responses.create</c> result, or the <c>response</c> of the final
/// server-sent event that <c>azd ai agent invoke --output raw</c> prints.
/// </para>
/// <para>
/// IDs, names, statuses, reasons, rule IDs, and errors are read as strings, which is what the Responses API and the
/// Contoso tools send. A value of another JSON type becomes its compact JSON text (Python kept the raw value), and a
/// lone string where a list belongs counts as a one-item list (Python iterated its characters). Inputs that made the
/// Python original fail, such as a decision that is not an object, are skipped instead.
/// </para>
/// </remarks>
public static class EvidenceSummarizer
{
    /// <summary>The label for a blocked receipt when no travel policy check ran.</summary>
    public const string NotReimbursableLabel = "Not reimbursable — blocked by Contoso travel policy";

    private static readonly JsonElement EmptyObject = PythonValues.Parse("{}");
    private static readonly string[] ReceiptRuleKeys = ["matched_rule", "conversion_rule"];

    /// <summary>Every outcome by code, with its tone and label.</summary>
    public static IReadOnlyDictionary<string, EvidenceOutcome> Outcomes { get; } = new ReadOnlyDictionary<string, EvidenceOutcome>(new OrderedDictionary<string, EvidenceOutcome>
    {
        ["booked"] = new("booked", "passed", "Booked (dry run) — choices meet Contoso travel policy"),
        ["checked"] = new("checked", "passed", "Checked — choices meet Contoso travel policy, not booked yet"),
        ["reimbursable"] = new("reimbursable", "passed", "Reimbursable — receipt meets Contoso travel policy"),
        ["partly_reimbursable"] = new("partly_reimbursable", "warning", "Partly reimbursable — some receipt lines are excluded"),
        ["blocked"] = new("blocked", "blocked", "Not approved — blocked by Contoso travel policy"),
        ["not_booked"] = new("not_booked", "warning", "Not booked — the booking step did not go through"),
        ["partial"] = new("partial", "warning", "Partly done — nothing matched some of the requirements"),
        ["error"] = new("error", "warning", "Not confirmed — a check returned an error"),
        ["unconfirmed"] = new("unconfirmed", "warning", "Not confirmed — no policy or receipt check ran"),
    });

    /// <summary>Summarizes a payload given as JSON text.</summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    /// <exception cref="ArgumentException">The payload is not a JSON object.</exception>
    public static EvidenceSummary Summarize(string payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        using var document = JsonDocument.Parse(payload);
        return Summarize(document.RootElement);
    }

    /// <summary>Summarizes a payload given as a <see cref="JsonNode"/>.</summary>
    /// <exception cref="ArgumentException">The payload is not a JSON object.</exception>
    public static EvidenceSummary Summarize(JsonNode payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return Summarize(payload.ToJsonString(ContosoJson.Options));
    }

    /// <summary>Summarizes a payload. The result holds copies, so the payload's document can be disposed afterwards.</summary>
    /// <exception cref="ArgumentException">The payload is not a JSON object.</exception>
    public static EvidenceSummary Summarize(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"A Responses payload is a JSON object, not {payload.ValueKind}.", nameof(payload));
        }

        var textParts = new List<string>();
        var timeline = new List<Step>();
        var citedRules = new HashSet<string>(StringComparer.Ordinal);
        var blockedDecisions = new List<JsonElement>();
        var blocked = false;
        var policyChecked = false;
        var policyErrors = new List<string>();
        JsonElement? finalCompliance = null;
        var receiptChecked = false;
        var receiptApproved = true;
        var receiptFlaggedLines = new List<JsonElement>();
        var receiptCitedRules = new HashSet<string>(StringComparer.Ordinal);
        var emptySearches = new List<string>();
        JsonElement? booking = null;

        foreach (var item in PythonValues.Items(PythonValues.Get(payload, "output")).Where(IsObject))
        {
            switch (PythonValues.String(PythonValues.Get(item, "type")))
            {
                case "message":
                    foreach (var content in PythonValues.Items(PythonValues.Get(item, "content")).Where(IsObject))
                    {
                        if (PythonValues.String(PythonValues.Get(content, "type")) is "output_text" or "text")
                        {
                            textParts.Add(PythonValues.String(PythonValues.Get(content, "text")) ?? "");
                        }
                    }

                    break;

                case "function_call":
                {
                    var arguments = item.TryGetProperty("arguments", out var rawArguments) ? ParseValue(rawArguments) : EmptyObject;
                    var tool = PythonValues.Text(PythonValues.Get(item, "name")) ?? "unknown";
                    if (tool == "submit_booking" && PythonValues.Get(arguments, "compliance_summary") is { ValueKind: JsonValueKind.Object } compliance)
                    {
                        finalCompliance = compliance;
                    }

                    timeline.Add(new Step(PythonValues.Text(PythonValues.Get(item, "call_id")), tool, arguments));
                    break;
                }

                case "function_call_output":
                {
                    var output = item.TryGetProperty("output", out var rawOutput) ? ParseValue(rawOutput) : EmptyObject;
                    var callId = PythonValues.Text(PythonValues.Get(item, "call_id"));
                    var target = timeline.FindLast(step => step.CallId == callId) ?? (timeline.Count > 0 ? timeline[^1] : null);
                    if (target is not null)
                    {
                        target.Result = output;
                    }

                    var tool = target?.Tool ?? "";
                    // An empty list, or only errors such as toolset 2's "Unknown place": the search found nothing.
                    if (tool.StartsWith("search_", StringComparison.Ordinal) && output.ValueKind == JsonValueKind.Array
                        && output.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("error", out _)))
                    {
                        emptySearches.Add(tool);
                    }

                    if (output.ValueKind != JsonValueKind.Object)
                    {
                        break;
                    }

                    if (tool == "submit_booking")
                    {
                        booking = output;
                    }

                    citedRules.UnionWith(PythonValues.Texts(PythonValues.Get(output, "cited_rule_ids")));
                    blocked = blocked || PythonValues.IsTruthy(PythonValues.Get(output, "hard_gate_blocked"));
                    blockedDecisions.AddRange(PythonValues.Items(PythonValues.Get(output, "blocked_decisions")));
                    if (tool == "check_travel_policy")
                    {
                        policyChecked = true;
                        policyErrors.AddRange(PythonValues.Texts(PythonValues.Get(output, "errors")));
                    }

                    if (tool == "extract_receipt")
                    {
                        receiptChecked = true;
                        var error = PythonValues.Get(output, "error");
                        if (PythonValues.IsTruthy(error))
                        {
                            receiptApproved = false;
                            policyErrors.Add(PythonValues.Text(error)!);
                        }

                        var policyNotes = PythonValues.Get(output, "policy_notes");
                        receiptApproved = receiptApproved && PythonValues.IsTruthy(PythonValues.Get(policyNotes, "reimbursable_category"));
                        receiptFlaggedLines.AddRange(PythonValues.Items(PythonValues.Get(output, "policy_flagged_lines")).Where(IsObject));
                        foreach (var key in ReceiptRuleKeys)
                        {
                            var rule = PythonValues.Get(policyNotes, key);
                            if (PythonValues.IsTruthy(rule))
                            {
                                receiptCitedRules.Add(PythonValues.Text(rule)!);
                            }
                        }
                    }

                    break;
                }
            }
        }

        if (finalCompliance is { } summary)
        {
            blocked = PythonValues.IsTruthy(PythonValues.Get(summary, "hard_gate_blocked"));
            blockedDecisions = [.. PythonValues.Items(PythonValues.Get(summary, "blocked_decisions"))];
            citedRules = new HashSet<string>(PythonValues.Texts(PythonValues.Get(summary, "cited_rule_ids")), StringComparer.Ordinal);
            policyErrors = [.. PythonValues.Texts(PythonValues.Get(summary, "errors"))];
            policyChecked = true;
        }

        citedRules.UnionWith(receiptCitedRules);
        foreach (var line in receiptFlaggedLines)
        {
            var rule = PythonValues.Get(line, "rule_id");
            if (PythonValues.IsTruthy(rule))
            {
                citedRules.Add(PythonValues.Text(rule)!);
            }
        }

        // One decision per (rule_id, reason): the first one's position with the last one's value, like a Python dict.
        var uniqueDecisions = new OrderedDictionary<(string? RuleId, string? Reason), JsonElement>();
        foreach (var decision in blockedDecisions.Where(IsObject))
        {
            uniqueDecisions[(PythonValues.Text(PythonValues.Get(decision, "rule_id")), PythonValues.Text(PythonValues.Get(decision, "reason")))] = decision;
        }

        var bookingStatus = PythonValues.Get(booking, "status");
        var code = Outcome(
            hasErrors: policyErrors.Count > 0,
            blocked,
            bookingStatus,
            hasEmptySearches: emptySearches.Count > 0,
            policyChecked,
            receiptChecked,
            receiptApproved,
            receiptFlagged: receiptFlaggedLines.Count > 0);
        var outcome = Outcomes[code];
        if (code == "blocked" && receiptChecked && !policyChecked)
        {
            outcome = outcome with { Label = NotReimbursableLabel };
        }

        var usage = PythonValues.Get(payload, "usage");
        return new EvidenceSummary(
            Assistant: string.Join("\n", textParts),
            ToolTimeline: [.. timeline.Select(step => new ToolStep(
                step.CallId,
                step.Tool,
                PythonValues.ToNode(step.Arguments),
                step.Result is { } result ? PythonValues.ToNode(result) : null))],
            Outcome: outcome,
            Policy: new PolicyEvidence(
                HardGateBlocked: blocked,
                CitedRuleIds: [.. citedRules.Order(StringComparer.Ordinal)],
                BlockedDecisions: [.. uniqueDecisions.Values.Select(PythonValues.ToObject)],
                ExcludedReceiptLines: [.. receiptFlaggedLines.Select(PythonValues.ToObject)],
                EmptySearches: [.. emptySearches],
                BookingStatus: PythonValues.Text(bookingStatus),
                BookingReason: PythonValues.Text(PythonValues.Get(booking, "reason")),
                Checked: policyChecked || receiptChecked,
                Approved: code is "booked" or "checked" or "reimbursable",
                DecisionType: policyChecked ? "travel" : receiptChecked ? "reimbursement" : "unconfirmed",
                Errors: [.. policyErrors],
                EvidenceGap: !blocked && citedRules.Count == 0),
            Usage: usage is { ValueKind: JsonValueKind.Object } usageObject ? PythonValues.ToObject(usageObject) : new JsonObject(),
            ResponseId: PythonValues.Text(PythonValues.Get(payload, "id")),
            Model: PythonValues.Text(PythonValues.Get(payload, "model")));
    }

    private static string Outcome(
        bool hasErrors,
        bool blocked,
        JsonElement? bookingStatus,
        bool hasEmptySearches,
        bool policyChecked,
        bool receiptChecked,
        bool receiptApproved,
        bool receiptFlagged)
    {
        if (hasErrors)
        {
            return "error";
        }

        if (blocked)
        {
            return "blocked";
        }

        if (PythonValues.String(bookingStatus) == "dry_run_success")
        {
            return "booked";
        }

        if (PythonValues.IsTruthy(bookingStatus))
        {
            return "not_booked";
        }

        if (hasEmptySearches)
        {
            return "partial";
        }

        if (receiptChecked && !policyChecked)
        {
            if (receiptFlagged)
            {
                return "partly_reimbursable";
            }

            return receiptApproved ? "reimbursable" : "unconfirmed";
        }

        return policyChecked ? "checked" : "unconfirmed";
    }

    /// <summary>Python's <c>_parse</c>: JSON text is parsed (empty text as <c>{}</c>, invalid text as <c>{"raw": text}</c>); other values pass through.</summary>
    private static JsonElement ParseValue(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return value;
        }

        var text = PythonValues.String(value)!;
        try
        {
            return PythonValues.Parse(text.Length == 0 ? "{}" : text);
        }
        catch (JsonException)
        {
            return PythonValues.Parse(new JsonObject { ["raw"] = text }.ToJsonString(ContosoJson.Options));
        }
    }

    private static bool IsObject(JsonElement value) => value.ValueKind == JsonValueKind.Object;

    private sealed class Step(string? callId, string tool, JsonElement arguments)
    {
        public string? CallId { get; } = callId;

        public string Tool { get; } = tool;

        public JsonElement Arguments { get; } = arguments;

        public JsonElement? Result { get; set; }
    }
}
