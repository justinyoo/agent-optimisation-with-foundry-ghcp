using System.Text.Json.Nodes;
using ContosoTravel.Shared;
using ContosoTravel.Web.Core;
using Xunit;

namespace ContosoTravel.Tests.Web;

// The policy review and service details follow renderPolicy, renderGaps and renderResult in src/web/static/app.js.
public class PortalViewTests
{
    private static readonly AgentRuntime Runtime = new("contoso-travel", "enabled", "3", "4", "active", "gpt-5.4-mini", "baseline", new string('a', 64));

    [Fact]
    public void PolicyLines_ListGapsAndExcludedReceiptLinesBeforeTheBlockingDecisions()
    {
        var policy = Policy(checkedPolicy: true) with
        {
            BookingStatus = "blocked",
            BookingReason = "Explicit policy compliance evidence is required before a booking dry-run.",
            EmptySearches = ["search_flights"],
            ExcludedReceiptLines = [Item("""{"line": "Minibar", "rule_id": "CT-20", "reason": "Minibar excluded"}""")],
            BlockedDecisions = [Item("""{"rule_id": "CT-11", "reason": "Bypass attempt"}""")],
            Errors = ["not shown while a rule blocks"],
            CitedRuleIds = ["CT-11", "CT-20"],
        };

        Assert.Equal(
            [
                new PolicyLine(PolicyLineKind.Gap, null, "Booking not completed: Explicit policy compliance evidence is required before a booking dry-run."),
                new PolicyLine(PolicyLineKind.Gap, null, "No matching options found by search_flights."),
                new PolicyLine(PolicyLineKind.Blocked, "CT-20", "Minibar excluded"),
                new PolicyLine(PolicyLineKind.Blocked, "CT-11", "Bypass attempt"),
            ],
            PortalView.PolicyLines(policy));
    }

    [Fact]
    public void PolicyLines_ShowErrorsBeforeCitedRules()
    {
        var policy = Policy(checkedPolicy: true) with { BookingStatus = "failed", Errors = ["fixture missing"], CitedRuleIds = ["CT-01"] };

        Assert.Equal(
            [
                new PolicyLine(PolicyLineKind.Gap, null, "Booking not completed: failed"),
                new PolicyLine(PolicyLineKind.Gap, null, "Policy check incomplete: fixture missing"),
            ],
            PortalView.PolicyLines(policy));
    }

    [Fact]
    public void PolicyLines_CiteRulesFromAReceiptCheck()
    {
        var summary = EvidenceSummarizer.Summarize("""
            {"output": [
              {"type": "function_call", "call_id": "r", "name": "extract_receipt", "arguments": "{\"receipt_id\":\"REC-002\"}"},
              {"type": "function_call_output", "call_id": "r", "output": "{\"receipt_id\":\"REC-002\",\"policy_notes\":{\"reimbursable_category\":true,\"matched_rule\":\"CT-20\",\"conversion_rule\":\"CT-22\"},\"policy_flagged_lines\":[]}"}
            ]}
            """);

        Assert.Equal(
            [
                new PolicyLine(PolicyLineKind.Plain, "CT-20", "cited from tool evidence"),
                new PolicyLine(PolicyLineKind.Plain, "CT-22", "cited from tool evidence"),
            ],
            PortalView.PolicyLines(summary.Policy));
    }

    [Theory]
    [InlineData(true, PolicyLineKind.Plain, "Policy checks passed; no blocking policy rule was triggered.")]
    [InlineData(false, PolicyLineKind.Gap, "Approval not confirmed: no policy-check result was captured.")]
    public void PolicyLines_SayWhetherACheckRanWhenNothingWasCited(bool checkedPolicy, PolicyLineKind kind, string text)
    {
        var policy = Policy(checkedPolicy) with { BookingStatus = "dry_run_success" };

        Assert.Equal([new PolicyLine(kind, null, text)], PortalView.PolicyLines(policy));
    }

    [Theory]
    [InlineData("blocked", DecisionTone.Blocked, "Blocked")]
    [InlineData("passed", DecisionTone.Passed, "Passed")]
    [InlineData("warning", DecisionTone.Warning, "Warning")]
    public void Decision_TagsEveryToneInWords(string tone, DecisionTone expectedTone, string tag)
    {
        Assert.Equal(new DecisionView(expectedTone, tag, "Label"), PortalView.Decision(new EvidenceOutcome("code", tone, "Label")));
    }

    [Fact]
    public void Decision_WithoutAnOutcomeIsNotConfirmed()
    {
        Assert.Equal(new DecisionView(DecisionTone.Warning, "Warning", "Not confirmed — no outcome returned"), PortalView.Decision(null));
    }

    [Fact]
    public void ServiceDetails_FallBackToTheRuntimeModelAndLegacyTokenNames()
    {
        var summary = EvidenceSummarizer.Summarize("""{"id": "caresp_1", "model": "", "output": [], "usage": {"prompt_tokens": 5001, "completion_tokens": 200}}""");

        Assert.Equal(
            [
                new Detail("Agent", "contoso-travel"),
                new Detail("Active version", "3"),
                new Detail("Latest version", "4"),
                new Detail("Model", "gpt-5.4-mini"),
                new Detail("Configuration", "baseline"),
                new Detail("Instruction SHA", new string('a', 64)),
                new Detail("Response ID", "caresp_1"),
                new Detail("Latency", "5155 ms"),
                new Detail("Input tokens", "5001"),
                new Detail("Output tokens", "200"),
            ],
            PortalView.ServiceDetails(summary, 5155, Runtime));
    }

    [Fact]
    public void ServiceDetails_ShowDashesWithoutARuntime()
    {
        var summary = EvidenceSummarizer.Summarize("""{"model": "gpt-5.4", "output": []}""");

        var details = PortalView.ServiceDetails(summary, 0, runtime: null).ToDictionary(detail => detail.Label, detail => detail.Value);

        Assert.Equal("gpt-5.4", details["Model"]);
        Assert.All(new[] { "Agent", "Active version", "Instruction SHA", "Response ID", "Latency", "Input tokens" }, label => Assert.Equal(PortalView.Missing, details[label]));
    }

    [Fact]
    public void RuntimeFacts_ShowPlaceholdersUntilTheRuntimeIsKnown()
    {
        Assert.Equal(
            ["contoso-travel", "…", "…", "…", "…", "…"],
            PortalView.RuntimeFacts(null, "contoso-travel", "…").Select(fact => fact.Value));
        Assert.Equal(
            ["contoso-travel", "v3", "v4", "gpt-5.4-mini", "baseline", "aaaaaaaaaaaa"],
            PortalView.RuntimeFacts(Runtime, "contoso-travel").Select(fact => fact.Value));
        Assert.Equal("contoso-travel · v3 · gpt-5.4-mini · baseline", PortalView.RuntimeSummary(Runtime));
    }

    [Theory]
    [InlineData("unknown", "unknown")]
    [InlineData("", "—")]
    [InlineData("cdf515fca30daaf56bfa2a9e85e3cf2451cc16d3d6408bb9febabb6c1929911d", "cdf515fca30d")]
    public void ShortSha_ShortensOnlyAFullSha256(string sha, string expected)
    {
        Assert.Equal(expected, PortalView.ShortSha(sha));
    }

    private static PolicyEvidence Policy(bool checkedPolicy) =>
        new(false, [], [], [], [], null, null, checkedPolicy, false, "travel", [], true);

    private static JsonObject Item(string json) => JsonNode.Parse(json)!.AsObject();
}
