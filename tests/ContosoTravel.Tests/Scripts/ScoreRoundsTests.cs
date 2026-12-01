using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class ScoreRoundsTests
{
    [Fact]
    public void Rounds_continue_the_label_numbering_in_runs_jsonl()
    {
        var runs = JsonNode.Parse("""[{"label": "v1"}, {"label": "v3"}, {"label": "v1"}, {"label": "v1-old"}]""")!.AsArray().Select(node => node!.AsObject());
        var startedAt = new DateTimeOffset(2026, 11, 30, 20, 33, 47, TimeSpan.FromHours(9));

        var previous = ScoreRounds.PreviousRounds(runs, "v1");

        Assert.Equal(2, previous);
        Assert.Equal("ct-v1-20261130T113347Z-r3", ScoreRounds.RunName("v1", startedAt, previous + 1));
    }

    [Fact]
    public void Recorded_lines_match_the_jq_and_python_output()
    {
        var line = ScoreRounds.RunsLine("v3", "3", "eval_1", "evalrun_1", "ct-v3-20261130T113720Z-r1");

        // jq -nc '{"label": $lbl, "version": $ver, "eval_id": $eval_id, "run_id": $run_id, "name": $name}'
        Assert.Equal("""{"label":"v3","version":"3","eval_id":"eval_1","run_id":"evalrun_1","name":"ct-v3-20261130T113720Z-r1"}""", JsonLines.ToLine(line));
        // score_version.py: print(json.dumps({"eval_id": ..., "run_id": ..., "report_url": ...}))
        Assert.Equal("""{"eval_id": "eval_1", "run_id": "evalrun_1", "report_url": null}""", ScoreRounds.ResultLine("eval_1", "evalrun_1", null));
    }

    [Fact]
    public void ReadSettings_reads_the_repository_eval_yaml_like_yaml_safe_load()
    {
        var configPath = Path.Combine(RepositoryPaths.FindRoot(), "src", "agent", "eval.yaml");

        var settings = ScoreRounds.ReadSettings(PyYaml.Load(File.ReadAllText(configPath)), Path.GetDirectoryName(configPath)!);

        Assert.Equal(("contoso-travel", "gpt-5.4-mini", "contoso-travel-scorecard", "1", 24), (settings.AgentName, settings.Judge, settings.EvaluatorName, settings.EvaluatorVersion, settings.MaxSamples));
        Assert.Equal(QuestionSets.PathFor(RepositoryPaths.FindRoot(), "testing"), settings.DatasetPath);
    }

    [Theory]
    [InlineData(null, 5)]
    [InlineData(3, 3)]
    [InlineData(10, 5)]
    [InlineData(-2, 3)]
    public void SelectRows_slices_like_python(int? maxSamples, int expected)
    {
        var rows = Enumerable.Range(1, 5).Select(i => new JsonObject { ["name"] = $"T-0{i}" }).ToList();

        Assert.Equal(expected, ScoreRounds.SelectRows(rows, maxSamples).Count);
    }

    [Fact]
    public void Requests_pin_the_agent_version_and_score_with_the_locked_scorecard()
    {
        var settings = new EvalSettings("contoso-travel", "gpt-5.4-mini", "contoso-travel-scorecard", "2", "testing.jsonl", null);
        JsonObject[] rows = [new() { ["name"] = "T-01", ["query"] = "q", ["level"] = "easy" }];

        var evaluation = ScoreRounds.EvaluationBody("ct-v3-x-r1", settings, rows);
        var run = ScoreRounds.RunBody("ct-v3-x-r1", settings, rows, "3");

        Assert.Equal(new[] { "name", "query", "level" }, evaluation["data_source_config"]!["item_schema"]!["properties"]!.AsObject().Select(pair => pair.Key));
        Assert.Equal(
            """{"type":"azure_ai_evaluator","name":"contoso-travel-scorecard","evaluator_name":"contoso-travel-scorecard","evaluator_version":"2","initialization_parameters":{"model":"gpt-5.4-mini"},"data_mapping":{"query":"{{item.query}}","response":"{{sample.output_items}}"}}""",
            evaluation["testing_criteria"]![0]!.ToJsonString());
        Assert.Equal("""{"type":"azure_ai_agent","name":"contoso-travel","version":"3"}""", run["data_source"]!["target"]!.ToJsonString());
        Assert.Equal("""[{"item":{"name":"T-01","query":"q","level":"easy"}}]""", run["data_source"]!["source"]!["content"]!.ToJsonString());
    }

    [Fact]
    public void StatusLine_shows_counts_once_the_run_reports_them()
    {
        Assert.Equal("Run status: queued", ScoreRounds.StatusLine(new JsonObject { ["status"] = "queued" }));
        Assert.Equal(
            "Run status: in_progress (2 passed, 1 failed, None errored)",
            ScoreRounds.StatusLine(JsonNode.Parse("""{"status": "in_progress", "result_counts": {"passed": 2, "failed": 1}}""")!.AsObject()));
        Assert.True(ScoreRounds.IsTerminal("canceled"));
        Assert.False(ScoreRounds.IsTerminal("in_progress"));
    }

    [Theory]
    [InlineData("""{"definition": {"init_parameters": {"required": ["model"], "properties": {"model": {}, "threshold": {}}}}}""", "model")]
    [InlineData("""{"definition": {"init_parameters": {"required": ["deployment_name"], "properties": {"deployment_name": {}}}}}""", "deployment_name")]
    [InlineData("""{"definition": {"type": "rubric"}}""", "model")]
    public void Judge_parameter_follows_the_evaluator_definition(string evaluator, string expected)
    {
        var parameter = ScoreRounds.JudgeParameter(JsonNode.Parse(evaluator)!.AsObject());
        var settings = new EvalSettings("contoso-travel", "gpt-5.4-mini", "contoso-travel-scorecard", "1", "testing.jsonl", null);
        JsonObject[] rows = [new() { ["query"] = "q" }];

        Assert.Equal(expected, parameter);
        Assert.Equal(
            $$"""{"{{expected}}":"gpt-5.4-mini"}""",
            ScoreRounds.EvaluationBody("n", settings, rows, parameter)["testing_criteria"]![0]!["initialization_parameters"]!.ToJsonString());
    }
}
