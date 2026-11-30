using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// The expected file is what run_agent_insights.py saved: json.dumps([without_ids(insight)], indent=2) + "\n".
public sealed class InsightFindingsTests
{
    [Fact]
    public void FileText_drops_ids_traces_evidence_and_times_like_without_ids()
    {
        var insight = JsonNode.Parse("""
            {"id": "ins_1", "monitor_id": "mon_1", "agent_name": "contoso-travel", "agent_version": "1", "title": "Caf\u00e9 \u2615 totals",
             "severity": "high", "category": "policy", "status": "open", "trace_count": 3, "created_at": 1796033190, "updated_at": 1796033191,
             "description": "Totals drift by 0.5%", "score": 1.0, "ratio": 1e-05,
             "details": {
               "highlighted_traces": [{"trace_id": "t1", "summary": "Paris \u00e9t\u00e9", "duration_ms": 1234.5, "total_tokens": 10, "timestamp": "2026-11-30T10:00:00Z"}],
               "linked_traces": [{"trace_id": "t2"}], "evidence": ["e"],
               "recommended_actions": {"proposed_fix": {"kind": "instructions", "change_ids": ["c1"], "text": "Cite CT-04"}}}}
            """)!.AsObject();

        Assert.Equal(
            """
            [
              {
                "agent_name": "contoso-travel",
                "agent_version": "1",
                "title": "Caf\u00e9 \u2615 totals",
                "severity": "high",
                "category": "policy",
                "status": "open",
                "trace_count": 3,
                "description": "Totals drift by 0.5%",
                "score": 1.0,
                "ratio": 1e-05,
                "details": {
                  "highlighted_traces": [
                    {
                      "summary": "Paris \u00e9t\u00e9",
                      "duration_ms": 1234.5,
                      "total_tokens": 10,
                      "timestamp": "2026-11-30T10:00:00Z"
                    }
                  ],
                  "recommended_actions": {
                    "proposed_fix": {
                      "kind": "instructions",
                      "text": "Cite CT-04"
                    }
                  }
                }
              }
            ]

            """.ReplaceLineEndings("\n"),
            InsightFindings.FileText([insight]));
        Assert.Equal("[]\n", InsightFindings.FileText([]));
    }

    [Fact]
    public void Runs_are_active_until_they_finish_and_print_their_error_code()
    {
        var running = JsonNode.Parse("""{"id": "run_1", "status": "Running", "model_deployment_name": "insights-judge", "error": null}""")!.AsObject();
        var failed = JsonNode.Parse("""{"id": "run_2", "status": "failed", "model_deployment_name": "insights-judge", "error": {"code": "TooManyRequests"}}""")!.AsObject();

        Assert.True(InsightFindings.IsActive(running));
        Assert.False(InsightFindings.IsActive(failed));
        Assert.False(InsightFindings.IsActive(new JsonObject()));
        Assert.Equal("- run_1: status=Running model=insights-judge error=none", InsightFindings.RunLine(running));
        Assert.Equal("- run_2: status=failed model=insights-judge error=TooManyRequests", InsightFindings.RunLine(failed));
    }
}
