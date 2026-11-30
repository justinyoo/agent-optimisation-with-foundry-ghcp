using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// One policy outcome, attributable to a CT rule in <c>policy/rules.json</c>.
/// </summary>
/// <remarks>Port of the <c>PolicyDecision</c> dataclass in <c>src/agent/policy_engine.py</c>.</remarks>
/// <param name="Allowed">False when the decision blocks the action (the hard gate).</param>
/// <param name="RuleId">The CT rule id, for example <c>CT-03</c>.</param>
/// <param name="Title">The rule title.</param>
/// <param name="Reason">Why the rule applies.</param>
/// <param name="Remediation">What the traveler can do instead.</param>
/// <param name="AlternativeId">A compliant fixture id to offer instead, when one exists.</param>
public sealed record PolicyDecision(
    bool Allowed,
    string RuleId,
    string Title,
    string Reason,
    string? Remediation = null,
    string? AlternativeId = null)
{
    /// <summary>The decision as the tools return it: <c>allowed</c>, <c>rule_id</c>, <c>title</c>, <c>reason</c>, <c>remediation</c>, <c>alternative_id</c>.</summary>
    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, ToolJsonContext.Default.PolicyDecision)!.AsObject();
}
