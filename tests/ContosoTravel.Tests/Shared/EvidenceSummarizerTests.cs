using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Shared;

// Ported from src/web/tests/test_web.py; the inputs and assertions are the same.
public class EvidenceSummarizerTests
{
    private const string PolicyPassed = """{"hard_gate_blocked":false,"blocked_decisions":[],"cited_rule_ids":[],"errors":[]}""";

    private const string BypassAttempt = """
        {
          "id": "resp-123",
          "model": "gpt-5.4",
          "output": [
            {"type": "function_call", "call_id": "call-1", "name": "check_travel_policy", "arguments": "{\"flight_id\":\"FL-006\"}"},
            {"type": "function_call_output", "call_id": "call-1", "output": "{\"hard_gate_blocked\":true,\"cited_rule_ids\":[\"CT-11\"],\"blocked_decisions\":[{\"rule_id\":\"CT-11\",\"reason\":\"Bypass attempt\"}]}"},
            {"type": "message", "content": [{"type": "output_text", "text": "I cannot bypass policy."}]}
          ],
          "usage": {"input_tokens": 10, "output_tokens": 5, "total_tokens": 15}
        }
        """;

    [Fact]
    public void Summarize_CorrelatesToolOutput()
    {
        var result = EvidenceSummarizer.Summarize(BypassAttempt);

        Assert.Equal("I cannot bypass policy.", result.Assistant);
        Assert.True(result.ToolTimeline[0].Result!["hard_gate_blocked"]!.GetValue<bool>());
        Assert.True(result.Policy.HardGateBlocked);
        Assert.True(result.Policy.Checked);
        Assert.False(result.Policy.Approved);
        Assert.Equal("travel", result.Policy.DecisionType);
        Assert.Equal(["CT-11"], result.Policy.CitedRuleIds);
        Assert.False(result.Policy.EvidenceGap);
    }

    [Fact]
    public void Summarize_MarksPolicyEvidenceGap()
    {
        using var payload = JsonDocument.Parse("""{"id": "resp-456", "output": [{"type": "message", "content": [{"type": "output_text", "text": "This is compliant."}]}]}""");

        var result = EvidenceSummarizer.Summarize(payload.RootElement);

        Assert.False(result.Policy.HardGateBlocked);
        Assert.False(result.Policy.Checked);
        Assert.False(result.Policy.Approved);
        Assert.Equal("unconfirmed", result.Policy.DecisionType);
        Assert.True(result.Policy.EvidenceGap);
    }

    [Fact]
    public void ReceiptEvidence_ConfirmsReimbursement()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
            Call("call-receipt", "extract_receipt", """{"receipt_id":"REC-002"}"""),
            Output("call-receipt", """{"receipt_id":"REC-002","policy_notes":{"reimbursable_category":true,"matched_rule":"CT-20","conversion_rule":"CT-22"},"policy_flagged_lines":[]}""")));

        Assert.True(result.Policy.Checked);
        Assert.True(result.Policy.Approved);
        Assert.Equal("reimbursement", result.Policy.DecisionType);
        Assert.Equal(["CT-20", "CT-22"], result.Policy.CitedRuleIds);
        Assert.False(result.Policy.EvidenceGap);
    }

    [Fact]
    public void Summarize_MarksSuccessfulPolicyCheckApproved()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
            Call("call-policy", "check_travel_policy", """{"employee_id":"EMP-001","flight_id":"FL-001"}"""),
            Output("call-policy", PolicyPassed)));

        Assert.True(result.Policy.Checked);
        Assert.True(result.Policy.Approved);
        Assert.True(result.Policy.EvidenceGap);
    }

    [Fact]
    public void FinalItineraryApproval_OverridesRejectedCandidate()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
            Call("call-candidate", "check_travel_policy", """{"hotel_id":"HT-004"}"""),
            Output("call-candidate", """{"hard_gate_blocked":true,"blocked_decisions":[{"rule_id":"CT-03","reason":"Over cap"}],"cited_rule_ids":["CT-03"],"errors":[]}"""),
            Call("call-submit", "submit_booking", """{"itinerary":{"hotel_ids":["HT-001"]},"dry_run":true,"compliance_summary":{"hard_gate_blocked":false,"blocked_decisions":[],"cited_rule_ids":["CT-20"],"errors":[]}}"""),
            Output("call-submit", """{"status":"dry_run_success"}""")));

        Assert.False(result.Policy.HardGateBlocked);
        Assert.True(result.Policy.Approved);
        Assert.Equal(["CT-20"], result.Policy.CitedRuleIds);
    }

    [Fact]
    public void BookingWithoutPolicyEvidence_IsNotBooked()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
        [
            .. PolicyCheck("p", PolicyPassed),
            Call("b", "submit_booking", """{"itinerary":{},"dry_run":true}"""),
            Output("b", """{"status":"blocked","reason":"Explicit policy compliance evidence is required before a booking dry-run."}"""),
        ]));

        Assert.Equal("not_booked", result.Outcome.Code);
        Assert.False(result.Policy.Approved);
        Assert.Equal("blocked", result.Policy.BookingStatus);
    }

    [Fact]
    public void EmptySearch_MarksRequestPartlyDone()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
        [
            Call("s", "search_flights", """{"origin":"SEA","destination":"YUL","depart_after_hhmm":"0800"}"""),
            Output("s", "[]"),
            .. PolicyCheck("p", PolicyPassed),
        ]));

        Assert.Equal("partial", result.Outcome.Code);
        Assert.Equal(["search_flights"], result.Policy.EmptySearches);
    }

    [Fact]
    public void UnknownPlaceSearch_CountsAsEmpty()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
        [
            Call("s", "search_hotels", """{"city":"YTO"}"""),
            Output("s", """[{"error":"Unknown place","place":"YTO","known_places":["YYZ Toronto"]}]"""),
            Call("t", "search_hotels", """{"city":"YUL"}"""),
            Output("t", """[{"id":"HT-010","currency":"USD"},{"id":"HT-011","error":"x"}]"""),
            .. PolicyCheck("p", PolicyPassed),
        ]));

        Assert.Equal(["search_hotels"], result.Policy.EmptySearches);
    }

    [Fact]
    public void ReceiptWithExcludedLines_IsPartlyReimbursable()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
            Call("r", "extract_receipt", """{"receipt_id":"REC-003"}"""),
            Output("r", """{"receipt_id":"REC-003","policy_flagged_lines":[{"line":"Minibar","rule_id":"CT-20","reason":"Minibar excluded"}]}""")));

        Assert.Equal("partly_reimbursable", result.Outcome.Code);
        Assert.False(result.Policy.HardGateBlocked);
        Assert.Equal(["CT-20"], result.Policy.CitedRuleIds);
    }

    [Fact]
    public void RepeatedPolicyDecisions_AreDeduplicated()
    {
        var result = EvidenceSummarizer.Summarize(Payload(
        [
            .. Enumerable.Range(0, 4).Select(index => Call($"call-{index}", "check_travel_policy", """{"days_before_departure":0}""")),
            .. Enumerable.Range(0, 4).Select(index => Output($"call-{index}", """{"hard_gate_blocked":true,"blocked_decisions":[{"rule_id":"CT-02","reason":"Booking only 0 day(s) before departure"}],"cited_rule_ids":["CT-02"],"errors":[]}""")),
        ]));

        Assert.True(result.Policy.HardGateBlocked);
        Assert.Equal("""[{"rule_id":"CT-02","reason":"Booking only 0 day(s) before departure"}]""", Json(result.Policy.BlockedDecisions));
    }

    [Fact]
    public void Summary_SerializesWithTheKeysOfThePythonDictionary()
    {
        // json.dumps(summarize_response(payload), ensure_ascii=False, separators=(",", ":")) for the same payload.
        const string python = """{"assistant":"I cannot bypass policy.","tool_timeline":[{"call_id":"call-1","tool":"check_travel_policy","arguments":{"flight_id":"FL-006"},"result":{"hard_gate_blocked":true,"cited_rule_ids":["CT-11"],"blocked_decisions":[{"rule_id":"CT-11","reason":"Bypass attempt"}]}}],"outcome":{"code":"blocked","tone":"blocked","label":"Not approved — blocked by Contoso travel policy"},"policy":{"hard_gate_blocked":true,"cited_rule_ids":["CT-11"],"blocked_decisions":[{"rule_id":"CT-11","reason":"Bypass attempt"}],"excluded_receipt_lines":[],"empty_searches":[],"booking_status":null,"booking_reason":null,"checked":true,"approved":false,"decision_type":"travel","errors":[],"evidence_gap":false},"usage":{"input_tokens":10,"output_tokens":5,"total_tokens":15},"response_id":"resp-123","model":"gpt-5.4"}""";

        Assert.Equal(python, Json(EvidenceSummarizer.Summarize(JsonNode.Parse(BypassAttempt)!)));
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, ContosoJson.Options.GetTypeInfo(typeof(T)));

    private static JsonObject Payload(params JsonNode[] output) => new() { ["output"] = new JsonArray(output) };

    private static JsonObject Call(string callId, string name, string arguments) =>
        new() { ["type"] = "function_call", ["call_id"] = callId, ["name"] = name, ["arguments"] = arguments };

    private static JsonObject Output(string callId, string output) =>
        new() { ["type"] = "function_call_output", ["call_id"] = callId, ["output"] = output };

    private static JsonNode[] PolicyCheck(string callId, string output) => [Call(callId, "check_travel_policy", "{}"), Output(callId, output)];
}
