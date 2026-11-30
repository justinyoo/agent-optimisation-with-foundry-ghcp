using System.Text.Json.Nodes;

namespace ContosoTravel.Shared;

/// <summary>
/// What one Responses API payload shows: the assistant's text, each tool call with its result, the policy and receipt
/// evidence, and a plain-language outcome.
/// </summary>
/// <remarks>
/// Serialized with <see cref="ContosoJson.Options"/>, a summary has the keys, key order, and values of the dictionary
/// that <c>summarize_response</c> in <c>src/web/evidence.py</c> returned, so result files keep their format.
/// </remarks>
/// <param name="Assistant">The assistant's message text; separate text parts are joined with <c>\n</c>.</param>
/// <param name="ToolTimeline">Every function call in order, with the output matched to it.</param>
/// <param name="Outcome">The plain-language outcome.</param>
/// <param name="Policy">The policy and receipt evidence behind the outcome.</param>
/// <param name="Usage">A copy of the payload's <c>usage</c> object, or an empty object.</param>
/// <param name="ResponseId">The payload's <c>id</c>.</param>
/// <param name="Model">The payload's <c>model</c>.</param>
public sealed record EvidenceSummary(
    string Assistant,
    IReadOnlyList<ToolStep> ToolTimeline,
    EvidenceOutcome Outcome,
    PolicyEvidence Policy,
    JsonObject Usage,
    string? ResponseId,
    string? Model);

/// <summary>One function call and the output matched to it.</summary>
/// <param name="CallId">The call's <c>call_id</c>.</param>
/// <param name="Tool">The function name, or <c>unknown</c> when the call has none.</param>
/// <param name="Arguments">
/// The arguments, parsed when they arrive as JSON text: an empty object when there are none, and
/// <c>{"raw": text}</c> when the text is not JSON.
/// </param>
/// <param name="Result">The output parsed the same way, or null when no output was matched to the call.</param>
public sealed record ToolStep(string? CallId, string Tool, JsonNode? Arguments, JsonNode? Result);

/// <summary>A plain-language outcome.</summary>
/// <param name="Code">
/// One of <c>booked</c>, <c>checked</c>, <c>reimbursable</c>, <c>partly_reimbursable</c>, <c>blocked</c>,
/// <c>not_booked</c>, <c>partial</c>, <c>error</c>, or <c>unconfirmed</c>.
/// </param>
/// <param name="Tone"><c>passed</c>, <c>warning</c>, or <c>blocked</c>; the portal styles the decision banner with it.</param>
/// <param name="Label">The sentence the portal shows.</param>
public sealed record EvidenceOutcome(string Code, string Tone, string Label);

/// <summary>The policy and receipt evidence in a response.</summary>
/// <param name="HardGateBlocked">True when a policy hard gate blocked a choice.</param>
/// <param name="CitedRuleIds">Every rule ID the tools cited, sorted and without repeats.</param>
/// <param name="BlockedDecisions">The blocking decisions, one per rule and reason, as the tools returned them.</param>
/// <param name="ExcludedReceiptLines">Receipt lines that policy excludes from reimbursement, as the tools returned them.</param>
/// <param name="EmptySearches">The search tools that found nothing, once per empty search.</param>
/// <param name="BookingStatus">The booking tool's <c>status</c>, such as <c>dry_run_success</c>.</param>
/// <param name="BookingReason">The booking tool's <c>reason</c>.</param>
/// <param name="Checked">True when a policy check or a receipt check ran.</param>
/// <param name="Approved">True when the outcome is <c>booked</c>, <c>checked</c>, or <c>reimbursable</c>.</param>
/// <param name="DecisionType"><c>travel</c>, <c>reimbursement</c>, or <c>unconfirmed</c>.</param>
/// <param name="Errors">Errors the policy and receipt checks reported.</param>
/// <param name="EvidenceGap">True when nothing was blocked and no rule was cited.</param>
public sealed record PolicyEvidence(
    bool HardGateBlocked,
    IReadOnlyList<string> CitedRuleIds,
    IReadOnlyList<JsonObject> BlockedDecisions,
    IReadOnlyList<JsonObject> ExcludedReceiptLines,
    IReadOnlyList<string> EmptySearches,
    string? BookingStatus,
    string? BookingReason,
    bool Checked,
    bool Approved,
    string DecisionType,
    IReadOnlyList<string> Errors,
    bool EvidenceGap);
