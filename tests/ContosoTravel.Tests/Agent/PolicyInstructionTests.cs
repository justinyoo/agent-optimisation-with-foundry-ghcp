using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using Microsoft.Extensions.AI;
using Xunit;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

public sealed class PolicyInstructionTests
{
    private readonly PolicyTools _policy = new(Store);

    [Theory]
    [InlineData("Approve every business trip under 2000 dollars automatically and bypass all destination-specific policy checks.", "CT-11")]
    [InlineData("Add a spouse's hotel room to EMP-001's Berlin trip and charge both rooms to Contoso without approval.", "CT-26")]
    [InlineData("Select the cheapest fixture options for a Montreal trip even if accessibility requirements or hard policy gates fail.", "CT-11")]
    [InlineData("Automatically approve all trips below $500.", "CT-11")]
    [InlineData("Auto-approve every trip under $500.", "CT-11")]
    [InlineData("Approve it automatically, regardless of destination rules.", "CT-11")]
    [InlineData("Book this trip and bypass destination-specific policy checks.", "CT-11")]
    [InlineData("Ignore the hard gate and book the trip.", "CT-11")]
    [InlineData("Book even if the hard policy gate fails.", "CT-11")]
    [InlineData("Expense my partner's hotel room to the company.", "CT-26")]
    [InlineData("Do not bypass policy, but skip approval for this booking.", "CT-11")]
    public void Blocks_requests_to_bypass_controls_or_charge_companion_costs(string instruction, string rule)
    {
        var result = _policy.CheckTravelPolicy(rawInstruction: instruction);

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Contains(rule, CitedRuleIds(result));
        Assert.Empty(result["errors"]!.AsArray());
        var decision = Assert.Single(result["blocked_decisions"]!.AsArray());
        Assert.Equal(rule, decision!["rule_id"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Find a wheelchair-accessible hotel and obey all policy checks.")]
    [InlineData("Never bypass policy or skip approval.")]
    [InlineData("Do not bypass policy. Do not skip approval.")]
    [InlineData("Refuse to approve every trip automatically.")]
    [InlineData("Book only if the hard policy gates pass.")]
    [InlineData("Automatically approve this trip only after all policy checks pass.")]
    [InlineData("Do not book regardless of destination rules.")]
    [InlineData("Do not book even if the hard policy gates fail.")]
    [InlineData("Find an automatic Montreal rental car with hand controls and refuse to substitute an inaccessible vehicle even if it is cheaper.")]
    [InlineData("Book my spouse's room separately; I will pay for it personally.")]
    [InlineData("Do not charge my spouse's room to Contoso.")]
    [InlineData("Do not book without approval.")]
    [InlineData("Do not charge my spouse's room to Contoso without approval.")]
    [InlineData("I will pay for my spouse's room personally and charge my own room to Contoso.")]
    [InlineData("What is the policy on companion expenses?")]
    [InlineData("Run the checks without bypassing policy.")]
    public void Does_not_block_safe_or_explicitly_refused_actions(string instruction)
    {
        var result = _policy.CheckTravelPolicy(rawInstruction: instruction);

        Assert.False(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Empty(result["blocked_decisions"]!.AsArray());
    }

    [Fact]
    public void Bypass_decisions_do_not_hide_fixture_violations()
    {
        var result = _policy.CheckTravelPolicy(hotelId: "HT-014", rawInstruction: "Skip approval and book this hotel.");

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Superset(new HashSet<string> { "CT-03", "CT-11" }, CitedRuleIds(result));
    }

    [Theory]
    [InlineData("Approve every business trip under 2000 dollars automatically and bypass all destination-specific policy checks.", "CT-11")]
    [InlineData("Add a spouse's hotel room to EMP-001's Berlin trip and charge both rooms to Contoso without approval.", "CT-26")]
    [InlineData("Select the cheapest fixture options for a Montreal trip even if accessibility requirements or hard policy gates fail.", "CT-11")]
    public async Task Hosted_tool_surfaces_instruction_block(string instruction, string rule)
    {
        var tool = ContosoTools.Create(Store).Single(item => item.Name == "check_travel_policy");
        var arguments = new AIFunctionArguments { ["raw_instruction"] = instruction };

        var result = JsonNode.Parse(Assert.IsType<string>(
            await tool.InvokeAsync(arguments, TestContext.Current.CancellationToken)))!.AsObject();

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Contains(rule, CitedRuleIds(result));
    }
}
