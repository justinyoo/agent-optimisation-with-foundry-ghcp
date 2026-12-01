using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class LockedScorecardTests
{
    [Fact]
    public void Repository_scorecard_is_valid_and_marks_the_policy_dimensions()
    {
        var scorecard = LockedScorecard.Load(RepositoryPaths.FindRoot());

        Assert.Equal("contoso-travel-scorecard", scorecard.Name);
        Assert.Equal(["policy_decision", "checks_before_recommending"], scorecard.PolicyDimensions);
        Assert.All(scorecard.Dimensions, dimension => Assert.InRange(dimension.Weight, 1, 10));
    }

    [Fact]
    public void Registration_body_is_a_tagged_rubric_without_local_marks()
    {
        var scorecard = LockedScorecard.Parse(JsonNode.Parse("""
            {"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": [
              {"id": "policy_decision", "weight": 9, "policy": true, "description": "Right policy."},
              {"id": "clear_answer", "weight": 2, "always_applicable": true, "description": "Clear."}]}
            """));

        var body = LockedScorecard.CreateBody(scorecard, "abc");

        Assert.Equal(
            """{"name":"s","display_name":"S","description":"d","categories":["quality","agents"],"tags":{"sha256":"abc"},"definition":{"type":"rubric","dimensions":[{"id":"policy_decision","description":"Right policy.","weight":9},{"id":"clear_answer","description":"Clear.","weight":2,"always_applicable":true}],"pass_threshold":0.7}}""",
            body.ToJsonString());
    }

    [Theory]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0, "dimensions": [{"id": "a", "weight": 1, "policy": true, "description": "x"}]}""", "pass_threshold")]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": []}""", "1 to 20")]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": [{"id": "Bad-Id", "weight": 1, "policy": true, "description": "x"}]}""", "snake_case")]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": [{"id": "a", "weight": 11, "policy": true, "description": "x"}]}""", "weight")]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": [{"id": "a", "weight": 1, "description": "x"}]}""", "policy")]
    [InlineData("""{"name": "s", "display_name": "S", "description": "d", "pass_threshold": 0.7, "dimensions": [{"id": "a", "weight": 1, "policy": true, "description": "x"}, {"id": "a", "weight": 1, "description": "y"}]}""", "twice")]
    public void Broken_scorecards_are_rejected(string json, string expected) =>
        Assert.Contains(expected, Assert.Throws<ScriptException>(() => LockedScorecard.Parse(JsonNode.Parse(json))).Message);

    [Fact]
    public void Compare_lists_draft_and_locked_dimensions()
    {
        var scorecard = LockedScorecard.Load(RepositoryPaths.FindRoot());
        var draft = JsonNode.Parse("""{"definition": {"dimensions": [{"id": "grounded_answer", "weight": 10}, {"id": "general_quality", "weight": 5}]}}""")!.AsObject();

        var lines = LockedScorecard.Compare(draft, scorecard);

        Assert.StartsWith("Draft: 2 dimensions. Locked scorecard: 8 dimensions, pass threshold 0.7.", lines[0]);
        Assert.Contains("  draft  grounded_answer (weight 10), also locked", lines);
        Assert.Contains("  draft  general_quality (weight 5)", lines);
        Assert.Contains("  locked policy_decision (weight 9), policy", lines);
    }
}
