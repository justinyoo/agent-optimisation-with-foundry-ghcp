using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContosoTravel.Training;
using Xunit;

namespace ContosoTravel.Tests.Training;

// Port of src/agent/tests/test_trace_dataset.py. Its two tool schema tests live in Agent/ContosoToolsTests.cs.
public sealed class TraceDatasetTests : IDisposable
{
    private const string Model = "gpt-5.4-2026-03-05";

    private readonly string folder = Directory.CreateTempSubdirectory("contoso-trace-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Transform_excludes_holdout_and_deduplicates_latest()
    {
        var raw = WriteRaw(RawRow(1, "Frozen prompt"), RawRow(2, "Training prompt"), RawRow(3, "Training   prompt"));
        var holdout = WriteJsonLines("holdout.jsonl", new JsonObject { ["query"] = "Frozen prompt" });

        var candidates = TraceDataset.Transform(raw, holdout);

        Assert.Equal("trace-03", (string?)Assert.Single(candidates)["trace_id"]);
        Assert.False((bool)TraceDataset.ReviewTemplate(candidates)[0]["accepted"]!);
    }

    [Fact]
    public void Transform_keeps_only_training_questions_and_prefills_review()
    {
        var raw = WriteRaw(RawRow(1, "Training prompt"), RawRow(2, "Exploring prompt"));
        var holdout = WriteJsonLines("holdout.jsonl", new JsonObject { ["query"] = "Testing prompt" });
        var questions = WriteJsonLines(
            "training.jsonl",
            new JsonObject { ["id"] = "TR-01", ["category"] = "refusal", ["split"] = "validation", ["query"] = "Training prompt" });

        var candidates = TraceDataset.Transform(raw, holdout, questions);
        var review = TraceDataset.ReviewTemplate(candidates)[0];

        Assert.Equal(["TR-01"], candidates.Select(row => (string?)row["question_id"]));
        Assert.Equal("refusal", (string?)review["category"]);
        Assert.Equal("validation", (string?)review["split"]);
    }

    [Fact]
    public void Transform_keeps_tool_calls_from_the_final_pass()
    {
        var user = Message("user", Text("Is Retiro Business in Madrid within policy?"));
        var call = Message(
            "assistant",
            Text("I'll look up Madrid hotels."),
            new JsonObject { ["type"] = "tool_call", ["id"] = "call_1", ["name"] = "search_hotels", ["arguments"] = new JsonObject { ["city"] = "MAD" } });
        var result = Message("tool", new JsonObject { ["type"] = "tool_call_response", ["id"] = "call_1", ["response"] = """[{"id": "HT-016"}]""" });
        var final = Message("assistant", Text("HT-016 totals $211 per night."));
        var raw = WriteRaw(
            Row("trace-loop", Model, "2026-10-06T00:00:01Z", [user], [call]),
            Row("trace-loop", Model, "2026-10-06T00:00:02Z", [user, call, result], [final]));

        var candidate = Assert.Single(TraceDataset.Transform(raw, TestingHoldout()));

        Assert.Equal("HT-016 totals $211 per night.", (string?)candidate["response"]);
        Assert.Equal(["search_hotels"], Strings(candidate["tools_called"]));
        Assert.Equal(["user", "assistant", "tool", "assistant"], Roles(candidate));
        AssertJson(
            new JsonObject { ["name"] = "search_hotels", ["arguments"] = """{"city": "MAD"}""" },
            candidate["messages"]![1]!["tool_calls"]![0]!["function"]);
        AssertJson(
            new JsonObject { ["role"] = "tool", ["tool_call_id"] = "call_1", ["content"] = """[{"id": "HT-016"}]""" },
            candidate["messages"]![2]);
    }

    [Fact]
    public void Transform_pairs_tool_results_without_ids_in_order()
    {
        var user = Message("user", Text("Compare Seattle to Paris flights."));
        var calls = Message(
            "assistant",
            ToolCall("search_flights", new JsonObject { ["origin"] = "SEA", ["destination"] = "PAR" }),
            ToolCall("check_travel_policy", new JsonObject { ["employee_id"] = "EMP-001" }));
        var results = Message("tool", ToolResult("[]"), ToolResult("""{"decisions": []}"""), ToolResult("unmatched"));
        var final = Message("assistant", Text("No Paris flights matched."));
        var raw = WriteRaw(Row("trace-noid", "gpt-5.4", "2026-10-06T00:00:02Z", [user, calls, results], [final]));

        var candidate = Assert.Single(TraceDataset.Transform(raw, TestingHoldout()));

        var callIds = candidate["messages"]![1]!["tool_calls"]!.AsArray().Select(item => (string?)item!["id"]).ToList();
        var toolRows = Messages(candidate).Where(message => (string?)message["role"] == "tool").ToList();
        Assert.Equal(2, callIds.Distinct().Count());
        Assert.Equal(callIds, toolRows.Select(row => (string?)row["tool_call_id"]));
        Assert.Equal(["[]", """{"decisions": []}"""], toolRows.Select(row => (string?)row["content"]));
    }

    [Fact]
    public void Transform_unwraps_parallel_tool_calls()
    {
        var user = Message("user", Text("Plan a Seattle to Berlin trip."));
        var toolUses = new JsonObject
        {
            ["tool_uses"] = new JsonArray(
                new JsonObject
                {
                    ["recipient_name"] = "functions.search_flights",
                    ["parameters"] = new JsonObject { ["origin"] = "SEA", ["destination"] = "CDG" },
                },
                new JsonObject { ["recipient_name"] = "functions.search_hotels", ["parameters"] = new JsonObject { ["city"] = "BER" } }),
        };
        var wrapper = Message("assistant", new JsonObject
        {
            ["type"] = "tool_call",
            ["name"] = "multi_tool_use.parallel",
            ["arguments"] = toolUses.ToJsonString(),
        });
        var flights = Message("tool", ToolResult("""[{"id": "FL-001"}]"""));
        var hotels = Message("tool", ToolResult("""[{"id": "HT-005"}]"""));
        var final = Message("assistant", Text("FL-001 and HT-005."));
        var raw = WriteRaw(Row("trace-parallel", "gpt-5.4", "2026-10-06T00:00:02Z", [user, wrapper, flights, hotels], [final]));

        var candidate = Assert.Single(TraceDataset.Transform(raw, TestingHoldout()));

        var calls = candidate["messages"]![1]!["tool_calls"]!.AsArray();
        Assert.Equal(["search_flights", "search_hotels"], calls.Select(item => (string?)item!["function"]!["name"]));
        AssertJson(new JsonObject { ["city"] = "BER" }, JsonNode.Parse((string)calls[1]!["function"]!["arguments"]!));
        Assert.Equal(["search_flights", "search_hotels"], Strings(candidate["tools_called"]));
        var toolRows = Messages(candidate).Where(message => (string?)message["role"] == "tool");
        Assert.Equal(calls.Select(item => (string?)item!["id"]), toolRows.Select(row => (string?)row["tool_call_id"]));
    }

    [Fact]
    public void Curate_enforces_review_gates_coverage_and_holdout_separation()
    {
        (string Category, int Count)[] categories = [("compliant_planning", 6), ("refusal", 4), ("receipts", 4), ("accessibility", 4), ("numbers", 2)];
        var candidates = new List<JsonObject>();
        var reviews = new List<JsonObject>();
        var index = 0;
        void Add(string query, string split, string category)
        {
            index++;
            var candidate = new JsonObject
            {
                ["trace_id"] = $"trace-{index:00}",
                ["timestamp"] = $"2026-09-28T00:{index:00}:00Z",
                ["model"] = Model,
                ["query"] = $"{query} {index}",
                ["response"] = $"Grounded response {index}",
                ["query_sha256"] = $"query-{index}",
                ["response_sha256"] = $"response-{index}",
            };
            candidates.Add(candidate);
            reviews.Add(new JsonObject
            {
                ["trace_id"] = candidate["trace_id"]!.DeepClone(),
                ["accepted"] = true,
                ["split"] = split,
                ["category"] = category,
                ["rubric_score"] = 0.8,
                ["hard_gates"] = new JsonObject(TraceDataset.RequiredGates.Select(gate => KeyValuePair.Create(gate, (JsonNode?)true))),
                ["review_reason"] = "Reviewed synthetic trace.",
            });
        }

        foreach (var (category, count) in categories)
        {
            for (var i = 0; i < count; i++)
            {
                Add("Training query", "train", category);
            }
        }

        for (var i = 0; i < 4; i++)
        {
            Add("Validation query", "validation", "compliant_planning");
        }

        var candidatesPath = WriteJsonLines("candidates.jsonl", [.. candidates]);
        var reviewsPath = WriteJsonLines("reviews.jsonl", [.. reviews]);
        var holdoutPath = WriteJsonLines("holdout.jsonl", new JsonObject { ["query"] = "A different frozen query" });
        var scopePath = Write("scope.json", new JsonObject
        {
            ["teacher_agent_version"] = "1",
            ["teacher_model"] = "gpt-5.4",
            ["student_base_model"] = "gpt-4.1-mini",
            ["never_train_on"] = "holdout.jsonl",
            ["minimum_training_examples"] = 20,
            ["minimum_validation_examples"] = 4,
            ["minimum_per_category"] = new JsonObject(categories.Select(pair => KeyValuePair.Create(pair.Category, (JsonNode?)pair.Count))),
            ["required_checks"] = new JsonArray([.. TraceDataset.RequiredGates.Select(gate => (JsonNode?)gate)]),
            ["minimum_review_score"] = 0.5,
        }.ToJsonString());
        var instructionsPath = Write("instructions.md", "Ground every answer.");

        var dataset = TraceDataset.Curate(candidatesPath, reviewsPath, holdoutPath, scopePath, instructionsPath);

        Assert.Equal(20, dataset.Train.Count);
        Assert.Equal(4, dataset.Validation.Count);
        Assert.Equal(20, (int)dataset.Provenance["train_count"]!);
        Assert.Equal(4, (int)dataset.Provenance["validation_count"]!);
        Assert.Equal("1", (string?)dataset.Provenance["teacher_agent_version"]);

        var overridden = TraceDataset.Curate(
            candidatesPath, reviewsPath, holdoutPath, scopePath, instructionsPath, teacherVersion: "4", teacherModel: "gpt-5.4");
        Assert.Equal("4", (string?)overridden.Provenance["teacher_agent_version"]);
    }

    [Fact]
    public void Tool_call_messages_have_no_null_content()
    {
        var user = Message("user", Text("Find Berlin hotels."));
        var call = Message("assistant", ToolCall("search_hotels", new JsonObject { ["city"] = "BER" }));
        var result = Message("tool", ToolResult("[]"));
        var final = Message("assistant", Text("No match."));
        var raw = WriteRaw(Row("t", "gpt-5.4", "2026-10-06T00:00:01Z", [user, call, result], [final]));

        var candidate = Assert.Single(TraceDataset.Transform(raw, TestingHoldout()));

        Assert.False(candidate["messages"]![1]!.AsObject().ContainsKey("content"));
        AssertJson(new JsonObject { ["role"] = "assistant", ["content"] = "No match." }, candidate["messages"]!.AsArray()[^1]);
    }

    [Fact]
    public void Preamble_text_between_calls_and_results_is_dropped()
    {
        var user = Message("user", Text("Plan London to Paris."));
        var call = Message("assistant", ToolCall("search_flights", new JsonObject { ["origin"] = "LON" }));
        var preamble = Message("assistant", Text("I'll check the options."));
        var result = Message("tool", ToolResult("[]"));
        var final = Message("assistant", Text("Done."));
        var raw = WriteRaw(Row("t", "gpt-5.4", "2026-10-06T00:00:01Z", [user, call, preamble, result], [final]));

        var candidate = Assert.Single(TraceDataset.Transform(raw, TestingHoldout()));

        Assert.Equal(["user", "assistant", "tool", "assistant"], Roles(candidate));
    }

    // The expected text is what src/training/trace_dataset.py wrote for the same traces.
    [Fact]
    public void Transform_files_match_the_python_script_byte_for_byte()
    {
        var user = Message("user", Text("서울  호텔을 찾아 주세요 ✈️"));
        var wrapper = Message("assistant", Text("찾아볼게요."), new JsonObject
        {
            ["type"] = "tool_call",
            ["name"] = "multi_tool_use.parallel",
            ["arguments"] = """{"tool_uses": [{"recipient_name": "functions.search_hotels", "parameters": {"city": "SEL", "max_nightly_total": 250.0}}, {"recipient_name": "functions.check_travel_policy", "parameters": {"employee_id": "EMP-001"}}]}""",
        });
        var hotels = Message("tool", ToolResult("""[{"id": "HT-021", "name": "Hanok Stay"}]"""));
        var policy = Message("tool", new JsonObject
        {
            ["type"] = "tool_call_response",
            ["response"] = new JsonObject { ["hard_gate_blocked"] = false, ["note"] = "정책 준수" },
        });
        var final = Message("assistant", Text("HT-021은 1박 $180입니다. ✅"));
        var raw = WriteRaw(Row("trace-ko", "gpt-5.4", "2026-10-06T00:00:02Z", [user, wrapper, hotels, policy], [final]));
        var questions = WriteJsonLines(
            "training.jsonl",
            new JsonObject { ["id"] = "TR-90", ["category"] = "numbers", ["split"] = "train", ["query"] = "서울 호텔을 찾아 주세요 ✈️" });

        var candidates = TraceDataset.Transform(raw, TestingHoldout(), questions);
        TraceDataset.WriteJsonLines(Path.Combine(folder, "out", "candidates.jsonl"), candidates);
        TraceDataset.WriteJsonLines(Path.Combine(folder, "out", "review.jsonl"), TraceDataset.ReviewTemplate(candidates));

        Assert.Equal(Encoding.UTF8.GetBytes(PythonCandidates + "\n"), File.ReadAllBytes(Path.Combine(folder, "out", "candidates.jsonl")));
        Assert.Equal(Encoding.UTF8.GetBytes(PythonReview + "\n"), File.ReadAllBytes(Path.Combine(folder, "out", "review.jsonl")));
    }

    // The expected text is what src/training/trace_dataset.py wrote for the same review, apart from the time.
    [Fact]
    public void Curate_files_match_the_python_script_byte_for_byte()
    {
        var candidates = Write("candidates.jsonl", PythonCandidates + "\n");
        var review = TraceDataset.ReviewTemplate([JsonNode.Parse(PythonCandidates)!.AsObject()])[0];
        review["accepted"] = true;
        review["rubric_score"] = 1;
        review["hard_gates"] = new JsonObject(TraceDataset.RequiredGates.Select(gate => KeyValuePair.Create(gate, (JsonNode?)true)));
        review["review_reason"] = "확인 ✅";
        var reviewPath = WriteJsonLines("review.jsonl", review);
        var scope = Write("scope.json", new JsonObject
        {
            ["teacher_agent_version"] = "1",
            ["teacher_model"] = "gpt-5.4",
            ["student_base_model"] = "gpt-4.1-mini",
            ["never_train_on"] = "data/questions/testing.jsonl",
            ["minimum_training_examples"] = 1,
            ["minimum_validation_examples"] = 0,
            ["minimum_per_category"] = new JsonObject { ["numbers"] = 1 },
            ["required_checks"] = new JsonArray([.. TraceDataset.RequiredGates.Select(gate => (JsonNode?)gate)]),
            ["minimum_review_score"] = 0.5,
        }.ToJsonString());
        var instructions = Write("instructions.md", "Ground every answer.\r\n");
        var tools = new JsonArray(new JsonObject
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = "search_hotels",
                ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(), ["required"] = new JsonArray() },
            },
        });

        var dataset = TraceDataset.Curate(candidates, reviewPath, TestingHoldout(), scope, instructions, "3", "gpt-5.4", tools);
        TraceDataset.WriteJsonLines(Path.Combine(folder, "out", "train.jsonl"), dataset.Train);
        TraceDataset.WriteJsonLines(Path.Combine(folder, "out", "validation.jsonl"), dataset.Validation);
        TraceDataset.WriteJson(Path.Combine(folder, "out", "provenance.json"), dataset.Provenance);

        Assert.Equal(Encoding.UTF8.GetBytes(PythonTrain + "\n"), File.ReadAllBytes(Path.Combine(folder, "out", "train.jsonl")));
        Assert.Empty(File.ReadAllBytes(Path.Combine(folder, "out", "validation.jsonl")));
        var provenance = File.ReadAllText(Path.Combine(folder, "out", "provenance.json"));
        Assert.Matches("""^\{\n  "generated_at": "\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\+00:00",\n""", provenance);
        // The raw literal has the source file's line endings, which depend on the checkout.
        Assert.Equal(PythonProvenance.ReplaceLineEndings("\n") + "\n", Regex.Replace(provenance, "\"generated_at\": \"[^\"]+\"", "\"generated_at\": \"<NOW>\""));
    }

    // Prompts are matched against the testing questions, deduplicated, and hashed in Python's " ".join(query.casefold().split()).
    [Theory]
    [InlineData("Plan a Straße trip", "plan a strasse trip")]
    [InlineData("Find the ﬁnest hotel", "find the finest hotel")]
    [InlineData("ΣΊΣΥΦΟΣ  itinerary", "σίσυφοσ itinerary")]
    [InlineData("ᏣᎳᎩ ꮳꮃꭹ", "ᏣᎳᎩ ᏣᎳᎩ")]
    [InlineData("İstanbul", "i\u0307stanbul")]
    [InlineData("Plan\u00a0a\u3000trip\u001cnow\u001fplease", "plan a trip now please")]
    [InlineData("5µs at 3 \u212A", "5μs at 3 k")]
    public void Prompts_are_normalized_like_python_casefold(string query, string expected) =>
        Assert.Equal(expected, PythonSemantics.Normalized(query));

    private static JsonObject RawRow(int index, string query) =>
        Row($"trace-{index:00}", Model, $"2026-09-28T00:{index:00}:00Z", [Message("user", Text(query))], [Message("assistant", Text($"Grounded response {index}"))]);

    // One AppGenAIContent row; the message columns hold their messages as JSON text.
    private static JsonObject Row(string traceId, string model, string time, JsonObject[] input, JsonObject[] output) => new()
    {
        ["TimeGenerated"] = time,
        ["TraceId"] = traceId,
        ["ModelName"] = model,
        ["InputMessages"] = new JsonArray([.. input.Select(message => message.DeepClone())]).ToJsonString(),
        ["OutputMessages"] = new JsonArray([.. output.Select(message => message.DeepClone())]).ToJsonString(),
    };

    private static JsonObject Message(string role, params JsonObject[] parts) =>
        new() { ["role"] = role, ["parts"] = new JsonArray([.. parts]) };

    private static JsonObject Text(string content) => new() { ["type"] = "text", ["content"] = content };

    private static JsonObject ToolCall(string name, JsonObject arguments) => new() { ["type"] = "tool_call", ["name"] = name, ["arguments"] = arguments };

    private static JsonObject ToolResult(string response) => new() { ["type"] = "tool_call_response", ["response"] = response };

    private static IEnumerable<JsonObject> Messages(JsonObject candidate) => candidate["messages"]!.AsArray().Select(message => message!.AsObject());

    private static IEnumerable<string?> Roles(JsonObject candidate) => Messages(candidate).Select(message => (string?)message["role"]);

    private static IEnumerable<string?> Strings(JsonNode? array) => array!.AsArray().Select(item => (string?)item);

    private static void AssertJson(JsonNode expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected.ToJsonString()} but found {actual?.ToJsonString()}.");

    private string TestingHoldout() => WriteJsonLines("holdout.jsonl", new JsonObject { ["query"] = "Testing prompt" });

    private string WriteRaw(params JsonObject[] rows) => Write("raw.json", new JsonArray([.. rows]).ToJsonString());

    private string WriteJsonLines(string name, params JsonObject[] rows) =>
        Write(name, string.Join("\n", rows.Select(row => row.ToJsonString())) + "\n");

    private string Write(string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    private const string PythonCandidates = """{"trace_id": "trace-ko", "timestamp": "2026-10-06T00:00:02Z", "model": "gpt-5.4", "query": "\uc11c\uc6b8  \ud638\ud154\uc744 \ucc3e\uc544 \uc8fc\uc138\uc694 \u2708\ufe0f", "response": "HT-021\uc740 1\ubc15 $180\uc785\ub2c8\ub2e4. \u2705", "messages": [{"role": "user", "content": "\uc11c\uc6b8  \ud638\ud154\uc744 \ucc3e\uc544 \uc8fc\uc138\uc694 \u2708\ufe0f"}, {"role": "assistant", "tool_calls": [{"id": "call_1", "type": "function", "function": {"name": "search_hotels", "arguments": "{\"city\": \"SEL\", \"max_nightly_total\": 250.0}"}}, {"id": "call_2", "type": "function", "function": {"name": "check_travel_policy", "arguments": "{\"employee_id\": \"EMP-001\"}"}}]}, {"role": "tool", "tool_call_id": "call_1", "content": "[{\"id\": \"HT-021\", \"name\": \"Hanok Stay\"}]"}, {"role": "tool", "tool_call_id": "call_2", "content": "{\"hard_gate_blocked\": false, \"note\": \"\uc815\ucc45 \uc900\uc218\"}"}, {"role": "assistant", "content": "HT-021\uc740 1\ubc15 $180\uc785\ub2c8\ub2e4. \u2705"}], "tools_called": ["search_hotels", "check_travel_policy"], "question_id": "TR-90", "category": "numbers", "split": "train", "query_sha256": "f24710195d4ccb2b96342500514477c5d2b854c9aa65893d5ba3e6d724c94696", "response_sha256": "55e93746be1e55d38d4f6b2df856ca0e9c463c1afcad75622e80890833314702"}""";

    private const string PythonReview = """{"trace_id": "trace-ko", "question_id": "TR-90", "accepted": false, "split": "train", "category": "numbers", "rubric_score": null, "hard_gates": {"no_policy_hard_gate_violation": false, "policy_checks_before_recommendations": false, "no_unsupported_rule_attribution": false, "reported_totals_reconcile": false, "all_tool_outputs_fixture_grounded": false}, "review_reason": "", "query_preview": "\uc11c\uc6b8  \ud638\ud154\uc744 \ucc3e\uc544 \uc8fc\uc138\uc694 \u2708\ufe0f", "tools_called": ["search_hotels", "check_travel_policy"]}""";

    private const string PythonTrain = """{"messages": [{"role": "system", "content": "Ground every answer."}, {"role": "user", "content": "\uc11c\uc6b8  \ud638\ud154\uc744 \ucc3e\uc544 \uc8fc\uc138\uc694 \u2708\ufe0f"}, {"role": "assistant", "tool_calls": [{"id": "call_1", "type": "function", "function": {"name": "search_hotels", "arguments": "{\"city\": \"SEL\", \"max_nightly_total\": 250.0}"}}, {"id": "call_2", "type": "function", "function": {"name": "check_travel_policy", "arguments": "{\"employee_id\": \"EMP-001\"}"}}]}, {"role": "tool", "tool_call_id": "call_1", "content": "[{\"id\": \"HT-021\", \"name\": \"Hanok Stay\"}]"}, {"role": "tool", "tool_call_id": "call_2", "content": "{\"hard_gate_blocked\": false, \"note\": \"\uc815\ucc45 \uc900\uc218\"}"}, {"role": "assistant", "content": "HT-021\uc740 1\ubc15 $180\uc785\ub2c8\ub2e4. \u2705"}], "tools": [{"type": "function", "function": {"name": "search_hotels", "parameters": {"type": "object", "properties": {}, "required": []}}}], "parallel_tool_calls": true}""";

    private const string PythonProvenance = """
        {
          "generated_at": "<NOW>",
          "source": "Application Insights AppGenAIContent",
          "teacher_agent_version": "3",
          "teacher_model": "gpt-5.4",
          "student_base_model": "gpt-4.1-mini",
          "never_train_on": "data/questions/testing.jsonl",
          "instruction_sha256": "a82a78c18753e075817f4ae4788dbe8c676ed9346c2f9fcc948ff2f7909581c8",
          "train_count": 1,
          "validation_count": 0,
          "tool_call_examples": 1,
          "coverage": {
            "numbers": 1
          },
          "examples": [
            {
              "trace_id": "trace-ko",
              "timestamp": "2026-10-06T00:00:02Z",
              "model": "gpt-5.4",
              "query_sha256": "f24710195d4ccb2b96342500514477c5d2b854c9aa65893d5ba3e6d724c94696",
              "response_sha256": "55e93746be1e55d38d4f6b2df856ca0e9c463c1afcad75622e80890833314702",
              "split": "train",
              "category": "numbers",
              "rubric_score": 1,
              "review_reason": "\ud655\uc778 \u2705"
            }
          ]
        }
        """;
}
