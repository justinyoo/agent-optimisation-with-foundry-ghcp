using System.Globalization;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class ClimbTests
{
    private static readonly string[] Policy = ["policy_decision"];

    [Fact]
    public void Paired_difference_is_deterministic_and_brackets_the_mean()
    {
        var before = Scores(0.50, 0.60, 0.70, 0.40, 0.55, 0.65);
        var after = Scores(0.62, 0.66, 0.79, 0.41, 0.70, 0.71);

        var first = Climb.Paired(before, after);
        var second = Climb.Paired(before, after);

        Assert.Equal(first, second);
        Assert.Equal(6, first.Questions);
        Assert.Equal(0.0817, first.Delta, 4);
        Assert.InRange(first.Delta, first.Low, first.High);
        Assert.True(first.Low > 0);
    }

    [Fact]
    public void Paired_difference_uses_only_questions_both_scored()
    {
        var difference = Climb.Paired(Scores(0.5, 0.5), new Dictionary<string, double> { ["T-02"] = 0.9, ["T-99"] = 0.1 });

        Assert.Equal(new PairedDifference(1, 0.4, 0.4, 0.4), difference with { Delta = Math.Round(difference.Delta, 10), Low = Math.Round(difference.Low, 10), High = Math.Round(difference.High, 10) });
        Assert.Equal(0, Climb.Paired(Scores(0.5), new Dictionary<string, double>()).Questions);
    }

    [Fact]
    public void Walk_keeps_the_best_version_and_only_moves_on_a_clear_gain_that_keeps_policy()
    {
        Attempt[] attempts =
        [
            AttemptOf("v2", Scores(0.48, 0.62, 0.58, 0.49, 0.61, 0.52), policy: 4.0),
            AttemptOf("v1", Scores(0.50, 0.60, 0.60, 0.50, 0.60, 0.50), policy: 4.0),
            AttemptOf("v3", Scores(0.70, 0.75, 0.72, 0.68, 0.77, 0.71), policy: 4.2),
            AttemptOf("v3-tools", Scores(0.85, 0.86, 0.84, 0.83, 0.88, 0.86), policy: 2.0),
        ];

        var steps = Climb.Walk(attempts, Policy);

        Assert.Equal(["v1", "v2", "v3", "v3-tools"], steps.Select(step => step.Label));
        Assert.Equal(["start", "flat", "up", "up"], steps.Select(step => step.Verdict));
        Assert.Equal(["start", "stay", "new best", "stay: policy went down"], steps.Select(step => step.Decision));
        Assert.Equal(["v1", "v1", "v3", "v3"], steps.Select(step => step.Best));
        Assert.Equal("v1", steps[2].ComparedWith);
        Assert.Equal(["policy_decision"], steps[3].PolicyDrops);
        Assert.StartsWith("Best so far: v3, +0.17 over v1 (95% interval [+", Climb.Summary(steps, attempts));
    }

    [Fact]
    public void A_flat_attempt_that_costs_clearly_less_is_a_cheaper_option()
    {
        var steps = Climb.Walk(
            [
                AttemptOf("v1", Scores(0.50, 0.60, 0.60, 0.50), policy: 4.0, cost: 0.020),
                AttemptOf("v2", Scores(0.51, 0.59, 0.61, 0.49), policy: 4.0, cost: 0.015),
            ],
            Policy);

        Assert.Equal("stay; 25% cheaper option", steps[1].Decision);
        Assert.Equal(-0.25, steps[1].CostChange!.Value, 6);
    }

    [Fact]
    public void Attempt_averages_rounds_per_question_and_prices_the_answers()
    {
        var prices = new ModelPrices("USD", 1_000_000, new Dictionary<string, (double, double, double)> { ["gpt-5.4"] = (2.5, 0.25, 15) });
        JsonObject[] items =
        [
            Item("T-01", 0.6, 4, "gpt-5.4", prompt: 8000, cached: 7000, completion: 400),
            Item("T-01", 0.8, 5, "gpt-5.4", prompt: 8000, cached: 7000, completion: 400),
            Item("T-02", 0.5, 3, "model-router", prompt: 1000, cached: 0, completion: 100),
            JsonNode.Parse("""{"datasource_item": {"name": "T-03"}, "results": [], "sample": {}}""")!.AsObject(),
        ];

        var attempt = Attempt.From("v1", "1", items, prices);

        Assert.Equal(0.7, attempt.Questions["T-01"], 10);
        Assert.Equal(0.5, attempt.Questions["T-02"], 10);
        Assert.Equal((0.6 + 0.8 + 0.5) / 3, attempt.Mean!.Value, 10);
        Assert.Equal(0.6, (attempt with { AnswerMean = null }).Mean!.Value, 10);
        Assert.False(attempt.Questions.ContainsKey("T-03"));
        Assert.Equal(4.5, attempt.Dimensions["policy_decision"]["T-01"], 10);
        Assert.Equal((1000 * 2.5 + 7000 * 0.25 + 400 * 15) / 1_000_000, attempt.CostPerAnswer!.Value, 12);
        Assert.Null(prices.CostOf(JsonNode.Parse("""{"model": "model-router", "usage": {"prompt_tokens": 1, "completion_tokens": 1}}""")!.AsObject()));
    }

    [Fact]
    public void Repository_prices_load()
    {
        var prices = ModelPrices.Load(RepositoryPaths.FindRoot());

        Assert.Equal("USD", prices.Currency);
        Assert.True(prices.Deployments.ContainsKey("gpt-5.4"));
    }

    [Fact]
    public void Table_and_charts_show_the_staircase()
    {
        Attempt[] attempts =
        [
            AttemptOf("v1", Scores(0.50, 0.60, 0.60, 0.50), policy: 4.0, cost: 0.02),
            AttemptOf("v3", Scores(0.70, 0.78, 0.74, 0.69), policy: 4.4, cost: 0.024),
        ];
        var steps = Climb.Walk(attempts, Policy);

        var table = Climb.Table(steps);
        var mermaid = Climb.Mermaid(steps);
        var svg = Climb.Svg(steps);

        Assert.Contains("| v1 | 1 | 0.55 | — | — | start | — | $0.0200 | start | v1 |", table);
        Assert.Contains("| v3 | 1 | 0.73 | +0.18 vs v1 | [+", table);
        Assert.Contains("| up | held | $0.0240 (+20%) | **new best** | v3 |", table);
        Assert.Contains("    bar [0.55, 0.73]", mermaid);
        Assert.Contains("    line [0.55, 0.73]", mermaid);
        Assert.StartsWith("<svg ", svg);
        Assert.Contains("fill=\"#16a34a\"", svg);
        Assert.Contains("stroke=\"#1d4ed8\"", svg);
    }

    private static Dictionary<string, double> Scores(params double[] scores) =>
        scores.Select((score, index) => (Question: $"T-{index + 1:00}", Score: score)).ToDictionary(pair => pair.Question, pair => pair.Score);

    private static Attempt AttemptOf(string label, Dictionary<string, double> questions, double policy, double? cost = null) => new(
        label,
        "1",
        questions,
        new Dictionary<string, IReadOnlyDictionary<string, double>>
        {
            ["policy_decision"] = questions.ToDictionary(pair => pair.Key, pair => policy + (pair.Value - 0.5)),
        },
        cost);

    private static JsonObject Item(string name, double score, int policy, string model, int prompt, int cached, int completion) =>
        JsonNode.Parse(string.Create(CultureInfo.InvariantCulture, $$"""
            {"datasource_item": {"name": "{{name}}"},
             "results": [{"score": {{score}}, "passed": true, "properties": {"dimension_scores": [{"id": "policy_decision", "score": {{policy}}, "applicable": true}, {"id": "dry_run_only", "score": 1, "applicable": false}] } }],
             "sample": {"model": "{{model}}", "usage": {"prompt_tokens": {{prompt}}, "cached_tokens": {{cached}}, "completion_tokens": {{completion}}, "total_tokens": {{prompt + completion}} } } }
            """))!.AsObject();
}
