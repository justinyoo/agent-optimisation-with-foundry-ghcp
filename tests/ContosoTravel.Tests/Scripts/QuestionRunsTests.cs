using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// Expected text comes from run_questions.py: parse_payload, json.dumps(record, ensure_ascii=False), and report().
public sealed class QuestionRunsTests
{
    private static readonly DateTimeOffset AskedAt = new(2026, 11, 30, 11, 52, 3, TimeSpan.Zero);

    private const string Payload = """
        {"id": "resp_1", "status": "completed", "model": "gpt-5.4-mini", "output": [
          {"type": "function_call", "call_id": "c1", "name": "check_travel_policy", "arguments": "{\"employee_id\":\"EMP-001\"}"},
          {"type": "function_call_output", "call_id": "c1", "output": "{\"hard_gate_blocked\":false,\"cited_rule_ids\":[\"CT-02\",\"CT-01\"],\"errors\":[]}"},
          {"type": "message", "content": [{"type": "output_text", "text": "Booking is allowed \u2014 caf\u00e9 \u2615"}]}],
         "usage": {"input_tokens": 0, "prompt_tokens": 120, "output_tokens": 30, "total_tokens": 150}}
        """;

    // What `azd ai agent invoke --output raw` prints: the HTTP status and headers, then the event stream.
    private static readonly string RawOutput =
        "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\n\r\n"
        + "event: response.created\r\ndata: {\"type\":\"response.created\",\"response\":{\"id\":\"resp_1\",\"status\":\"in_progress\"}}\r\n\r\n"
        + "event: response.output_text.delta\r\ndata: {\"type\":\"response.output_text.delta\",\"delta\":\"Hi\"}\r\n\r\n"
        + "event: response.completed\r\ndata: {\"type\":\"response.completed\",\"response\":" + JsonNode.Parse(Payload)!.ToJsonString() + "}\r\n\r\n";

    [Fact]
    public void Answered_record_matches_the_line_run_questions_py_wrote()
    {
        var payload = QuestionRuns.ParsePayload(RawOutput);

        Assert.NotNull(payload);
        var record = QuestionRuns.Record("E-01", "easy", "paris", 2, "3", AskedAt, QuestionRuns.Answered(12.3, EvidenceSummarizer.Summarize(payload.Value)));
        Assert.Equal(
            """{"question": "E-01", "group": "easy", "family": "paris", "repeat": 2, "version": "3", "asked_at": "2026-11-30T11:52:03+00:00", "ok": true, "seconds": 12.3, "outcome": "checked", "tools": ["check_travel_policy"], "cited_rules": ["CT-01", "CT-02"], "input_tokens": 120, "output_tokens": 30, "total_tokens": 150, "model": "gpt-5.4-mini", "response_id": "resp_1", "answer": "Booking is allowed — café ☕"}""",
            PythonJson.Dumps(record, ensureAscii: false));
        Assert.Equal("[  3/24] E-01         checked                12.3s", QuestionRuns.Progress(3, 24, record));
    }

    [Theory]
    [InlineData("data: {\"type\":\"response.failed\",\"response\":{\"id\":\"r\",\"status\":\"failed\"}}")]
    [InlineData("data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\ndata: {\"type\":\"response.incomplete\",\"response\":{\"status\":\"incomplete\"}}")]
    [InlineData("ERROR: agent contoso-travel was not found")]
    public void ParsePayload_returns_null_when_the_agent_did_not_complete_an_answer(string output) =>
        Assert.Null(QuestionRuns.ParsePayload(output));

    [Fact]
    public void ParsePayload_reads_a_response_without_events_from_the_outer_braces()
    {
        var payload = QuestionRuns.ParsePayload("HTTP/1.1 200 OK\n\n{\"id\": \"resp_2\", \"status\": \"in_progress\"}\n");

        Assert.Equal("resp_2", payload?.GetProperty("id").GetString());
    }

    [Fact]
    public void Failed_record_keeps_the_stripped_last_600_characters_of_stderr_or_else_stdout()
    {
        var record = QuestionRuns.Record("H-02", "hard", "tokyo", 1, "3", AskedAt, QuestionRuns.Failed(300.0, new string('x', 700) + "  tail error  \n", "ignored"));

        Assert.Equal(
            $$"""{"question": "H-02", "group": "hard", "family": "tokyo", "repeat": 1, "version": "3", "asked_at": "2026-11-30T11:52:03+00:00", "ok": false, "seconds": 300.0, "error": "{{new string('x', 585)}}  tail error"}""",
            PythonJson.Dumps(record, ensureAscii: false));
        Assert.Equal("from stdout", QuestionRuns.Failed(1.0, "", " from stdout\n")["error"]!.GetValue<string>());
    }

    [Fact]
    public void Report_matches_the_python_summary_table()
    {
        var records = JsonNode.Parse("""
            [
              {"group": "medium", "ok": true, "seconds": 9.0, "total_tokens": 0, "tools": ["a"], "outcome": "checked"},
              {"group": "easy", "ok": true, "seconds": 10.5, "total_tokens": 150, "tools": ["a", "b"], "outcome": "checked"},
              {"group": "easy", "ok": true, "seconds": 7.25, "total_tokens": 201, "tools": ["a", "b", "c"], "outcome": "blocked"},
              {"group": "easy", "ok": false, "seconds": 300.0, "error": "boom"},
              {"group": "easy", "ok": true, "seconds": 8.0, "total_tokens": 160, "tools": ["a", "b"], "outcome": "blocked"},
              {"group": null, "ok": true, "seconds": 1.0, "total_tokens": null, "tools": [], "outcome": "unconfirmed"},
              {"group": "travel", "ok": false, "seconds": 2.0, "error": "x"}
            ]
            """)!.AsArray().Select(node => node!.AsObject());

        Assert.Equal(
            """
            | Group | Asked | Answered | Errors | P50 s | P95 s | Avg tokens | Avg tool calls | Outcomes |
            |---|---:|---:|---:|---:|---:|---:|---:|---|
            | easy | 4 | 3 | 1 | 8.0 | 10.5 | 170 | 2.3 | blocked 2, checked 1 |
            | medium | 1 | 1 | 0 | 9.0 | 9.0 | — | 1 | checked 1 |
            | None | 1 | 1 | 0 | 1.0 | 1.0 | — | 0 | unconfirmed 1 |
            | travel | 1 | 0 | 1 | — | — | — | — |  |
            """.ReplaceLineEndings("\n"),
            QuestionRuns.Report(records));
    }

    [Fact]
    public void Times_use_the_python_formats() =>
        Assert.Equal(
            ("2026-11-30T11:52:03+00:00", "20261130T115203Z", 12.35),
            (QuestionRuns.IsoSeconds(AskedAt), QuestionRuns.Stamp(AskedAt), QuestionRuns.Seconds(TimeSpan.FromMilliseconds(12_345.6))));
}
