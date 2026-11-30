using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// The expected tables come from compare_scores.py's summarize, table, and dimension_table on the same items.
public sealed class ScoreComparisonTests
{
    private static readonly Dictionary<string, string> Levels = new() { ["T-01"] = "easy", ["T-02"] = "medium", ["T-03"] = "hard", ["T-04"] = "hard" };

    [Fact]
    public void Tables_match_compare_scores_py()
    {
        const string dimsA = """[{"id": "policy", "score": 4, "applicable": true}, {"id": "numbers", "score": 3.5, "applicable": true}, {"id": "na", "score": 1, "applicable": false}]""";
        const string dimsB = """[{"id": "policy", "score": 2, "applicable": true}, {"id": "numbers", "score": 2, "applicable": true}]""";
        JsonObject[] v1 =
        [
            Item("T-01", "\"easy\"", "0.75", "true", dimsA, "7866.18", "8000"),
            Item("T-02", "null", "\"0.5\"", "false", dimsB, "10612.5", "8113"),
            JsonNode.Parse("""{"datasource_item": {"name": "T-03"}, "results": [], "sample": {}}""")!.AsObject(),
            Item("T-04", "\"hard\"", "0.125", "false", "[]", "0", "0"),
        ];
        JsonObject[] v3 = [Item("T-01", "\"easy\"", "0.375", "true", dimsB, "7999.99", "5789")];

        ScoreSummary[] rows =
        [
            ScoreComparison.Summarize("v1", "1", v1, Levels),
            ScoreComparison.Summarize("v3", "3", v3, Levels),
            ScoreComparison.Summarize("v9", "9", [], Levels),
        ];

        Assert.Equal(
            """
            | Version | Agent | Rows scored | Mean score | Change vs v1 | Pass rate | Easy | Medium | Hard | Weakest area | P50 s | P95 s | Avg agent tokens |
            |---|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|---:|---:|
            | v1 | 1 | 3 | 0.46 | +0.00 | 33% | 0.75 | 0.50 | 0.12 | numbers (2.8) | 7.9 | 10.6 | 8056 |
            | v3 | 3 | 1 | 0.38 | -0.08 | 100% | 0.38 | — | — | policy (2.0) | 8.0 | 8.0 | 5789 |
            | v9 | 9 | 0 | — | — | — | — | — | — | — | — | — | — |

            | Dimension (1-5) | v1 | v3 | v9 |
            |---|---:|---:|---:|
            | `numbers` | 2.75 | 2.00 | — |
            | `policy` | 3.00 | 2.00 | — |
            """.ReplaceLineEndings("\n"),
            ScoreComparison.Table(rows) + "\n\n" + ScoreComparison.DimensionTable(rows));
        Assert.Equal(1, rows[0].Errors);
    }

    [Fact]
    public void GroupRuns_orders_labels_like_the_session_and_shows_the_last_version()
    {
        var runs = JsonNode.Parse("""
            [{"label": "v3", "version": "3"}, {"label": "custom", "version": "7"}, {"label": "v1", "version": "1"}, {"label": "v3", "version": "4"}]
            """)!.AsArray().Select(node => node!.AsObject());

        var groups = ScoreComparison.GroupRuns(runs);

        Assert.Equal(new[] { "v1", "v3", "custom" }, groups.Select(group => group.Label));
        Assert.Equal("4", ScoreComparison.Version(groups[1].Runs));
    }

    private static JsonObject Item(string name, string level, string score, string passed, string dimensions, string latency, string tokens) =>
        JsonNode.Parse($$$"""
            {"datasource_item": {"name": "{{{name}}}", "level": {{{level}}}},
             "results": [{"score": {{{score}}}, "passed": {{{passed}}}, "properties": {"dimension_scores": {{{dimensions}}}}}],
             "sample": {"latency_ms": {{{latency}}}, "usage": {"total_tokens": {{{tokens}}} } } }
            """)!.AsObject();
}
