using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// The expected prompts come from build_scorecard.py's generation_prompt with the same guidance, findings, and files.
public sealed class ScorecardDraftTests
{
    private const string Guidance = """
        {"name": "contoso-travel-scorecard", "display_name": "Scorecard \u2713", "pass_threshold": 0.5, "weights": [1, 2.5, 1e-05], "note": "caf\u00e9"}
        """;

    private const string GuidanceSection = """
        ## Guidance
        {
          "name": "contoso-travel-scorecard",
          "display_name": "Scorecard \u2713",
          "pass_threshold": 0.5,
          "weights": [
            1,
            2.5,
            1e-05
          ],
          "note": "caf\u00e9"
        }
        """;

    private const string Task = "Draft a rubric evaluator for the Contoso Travel Concierge. Base the dimensions on what the v1 traces actually show, "
        + "use the guidance as a starting point, and keep cost and latency out of the quality score.";

    // Python read "Line 1\r\nLine 2\n" and "Policy é\rend" with read_text, which turns every line ending into \n.
    private const string Instructions = "Line 1\nLine 2\n";
    private const string Policy = "Policy é\nend";

    [Fact]
    public void GenerationPrompt_matches_python_with_and_without_findings()
    {
        var guidance = JsonNode.Parse(Guidance)!.AsObject();
        var findings = JsonNode.Parse("""
            [{"title": "Totals", "severity": "high", "trace_count": 2, "description": "d",
              "details": {"highlighted_traces": [{"summary": "s0"}, {"summary": "s1"}, {"summary": "s2"}, {"summary": "s3"}],
                          "recommended_actions": {"proposed_fix": {"text": "fix \u2014 it"}}}},
             {"title": "Second"}]
            """)!.AsArray();
        var briefs = """
            ## Insights findings from v1
            [
              {
                "title": "Totals",
                "severity": "high",
                "traces": 2,
                "description": "d",
                "proposed_fix": {
                  "text": "fix \u2014 it"
                },
                "examples": [
                  "s0",
                  "s1",
                  "s2"
                ]
              },
              {
                "title": "Second",
                "severity": null,
                "traces": null,
                "description": null,
                "proposed_fix": null,
                "examples": []
              }
            ]
            """;

        Assert.Equal(
            Expected(briefs),
            ScorecardDraft.GenerationPrompt(guidance, findings, Instructions, Policy));
        Assert.Equal(
            Expected("## Insights findings from v1\nNone saved."),
            ScorecardDraft.GenerationPrompt(guidance, [], Instructions, Policy));
    }

    [Theory]
    [InlineData("""{"description": "d", "suggested_dimensions": ["a"], "must_never": ["b"], "allow": ["c"], "pass_threshold": 0.7}""", "scorecard guidance is missing name")]
    [InlineData("""{"name": "n", "description": "d", "suggested_dimensions": [], "must_never": ["b"], "allow": ["c"], "pass_threshold": 0.7}""", "scorecard guidance is missing suggested_dimensions")]
    [InlineData("""{"name": "n", "description": "d", "suggested_dimensions": ["a"], "must_never": ["b"], "allow": ["c"], "pass_threshold": 0.5}""", "scorecard pass_threshold must stay 0.7, the locked scorecard's")]
    [InlineData("""{"name": "n", "description": "d", "suggested_dimensions": ["a"], "must_never": ["b"], "allow": ["c"], "pass_threshold": "0.7"}""", "scorecard pass_threshold must stay 0.7, the locked scorecard's")]
    public void CheckGuidance_rejects_what_load_guidance_rejected(string guidance, string message) =>
        Assert.Equal(message, Assert.Throws<ScriptException>(() => ScorecardDraft.CheckGuidance(JsonNode.Parse(guidance))).Message);

    [Fact]
    public void Repository_guidance_drafts_its_own_evaluator_next_to_the_locked_scorecard()
    {
        var guidance = ScorecardDraft.CheckGuidance(JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.FindRoot(), "data", "scorecard-guidance.json"))));
        var locked = LockedScorecard.Load(RepositoryPaths.FindRoot());

        Assert.Equal("contoso-travel-scorecard-draft", guidance["name"]!.GetValue<string>());
        Assert.NotEqual(locked.Name, guidance["name"]!.GetValue<string>());
        Assert.Equal(0.7, locked.PassThreshold);
    }

    [Fact]
    public void OperationId_changes_exactly_when_the_request_changes()
    {
        var request = JsonNode.Parse("""{"sources": [{"type": "prompt", "prompt": "p"}, {"type": "traces", "start_time": 1, "end_time": 2}], "model": "gpt-5.4-mini", "evaluator_name": "s"}""")!;
        var reordered = JsonNode.Parse("""{"evaluator_name": "s", "model": "gpt-5.4-mini", "sources": [{"prompt": "p", "type": "prompt"}, {"end_time": 2, "start_time": 1, "type": "traces"}]}""")!;
        var newFindings = JsonNode.Parse(request.ToJsonString().Replace("\"p\"", "\"p with a new finding\"", StringComparison.Ordinal))!;
        var newWindow = JsonNode.Parse(request.ToJsonString().Replace("\"end_time\":2", "\"end_time\":3", StringComparison.Ordinal))!;

        var id = ScorecardDraft.OperationId(request);

        Assert.Matches("^ct-scorecard-[0-9a-f]{24}$", id);
        Assert.Equal(id, ScorecardDraft.OperationId(reordered));
        Assert.NotEqual(id, ScorecardDraft.OperationId(newFindings));
        Assert.NotEqual(id, ScorecardDraft.OperationId(newWindow));
    }

    [Fact]
    public void TraceWindow_spans_five_minutes_before_to_fifteen_minutes_after_the_run()
    {
        var (start, end) = ScorecardDraft.TraceWindow(JsonNode.Parse("""{"started_at": "2026-11-30T10:11:30+00:00", "finished_at": "2026-11-30T10:20:00+00:00"}"""));
        var (_, unfinished) = ScorecardDraft.TraceWindow(JsonNode.Parse("""{"started_at": "2026-11-30T10:11:30+00:00", "finished_at": null}"""));

        Assert.Equal("2026-11-30T10:06:30+00:00", ScorecardDraft.Iso(start));
        Assert.Equal("2026-11-30T10:35:00+00:00", ScorecardDraft.Iso(end));
        Assert.Equal("2026-11-30T10:26:30+00:00", ScorecardDraft.Iso(unfinished));
    }

    [Fact]
    public void LatestVersion_reuses_the_highest_numbered_version()
    {
        var versions = JsonNode.Parse("""[{"name": "s", "version": "2"}, {"name": "s", "version": "10"}, {"name": "s", "version": "9"}]""")!.AsArray().Select(node => node!.AsObject()).ToList();

        Assert.Equal("10", ScorecardDraft.LatestVersion(versions)?["version"]?.GetValue<string>());
        Assert.Null(ScorecardDraft.LatestVersion([]));
    }

    private static string Expected(string findingsSection) =>
        string.Join("\n\n", Task, GuidanceSection.ReplaceLineEndings("\n"), findingsSection.ReplaceLineEndings("\n"), "## Agent instructions (v1)\n" + Instructions, "## Contoso travel policy\n" + Policy);
}
