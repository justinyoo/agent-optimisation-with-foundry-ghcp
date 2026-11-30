// The logic of src/training/trace-dataset.cs (`#:include TraceDataset.cs`). It carries no #: directives, so the test
// project compiles it as a plain source.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;
using static ContosoTravel.Training.PythonSemantics;

namespace ContosoTravel.Training;

/// <summary>The files <see cref="TraceDataset.Curate"/> produces: fine-tuning rows and their provenance.</summary>
/// <param name="Train">The training rows, sorted by trace ID.</param>
/// <param name="Validation">The validation rows, sorted by trace ID.</param>
/// <param name="Provenance">Where the rows came from and how they were reviewed.</param>
public sealed record CuratedDataset(IReadOnlyList<JsonObject> Train, IReadOnlyList<JsonObject> Validation, JsonObject Provenance);

/// <summary>
/// Turns reviewed Foundry traces into deterministic supervised fine-tuning (SFT) datasets.
/// </summary>
/// <remarks>
/// <para>
/// Port of <c>src/training/trace_dataset.py</c>. <see cref="Transform"/> reads the Application Insights
/// <c>AppGenAIContent</c> rows that <c>az monitor log-analytics query -o json</c> printed and keeps the latest final
/// answer per prompt, <see cref="ReviewTemplate"/> pre-fills the review sheet, and <see cref="Curate"/> enforces the
/// review and writes the train, validation, and provenance data.
/// </para>
/// <para>
/// The files match the Python script's byte for byte: JSON Lines rows are <c>json.dumps(row)</c> (ASCII only, with
/// <c>", "</c> and <c>": "</c> separators), the provenance is <c>json.dumps(provenance, indent=2)</c>, and every file
/// is UTF-8 with <c>\n</c> line endings. Prompts are compared and hashed in the script's normalized form,
/// <c>" ".join(query.casefold().split())</c>.
/// </para>
/// </remarks>
public static class TraceDataset
{
    /// <summary>The review checks every accepted trace must pass, in the order <c>data/fine-tuning-review.json</c> lists them.</summary>
    public static IReadOnlyList<string> RequiredGates { get; } =
    [
        "no_policy_hard_gate_violation",
        "policy_checks_before_recommendations",
        "no_unsupported_rule_attribution",
        "reported_totals_reconcile",
        "all_tool_outputs_fixture_grounded",
    ];

    /// <summary>
    /// Builds one candidate per prompt from the harvested trace rows: the newest final answer that is not a testing
    /// question, as fine-tuning chat messages from the last user turn on. Candidates are sorted by timestamp, then trace ID.
    /// </summary>
    /// <param name="rawPath">The JSON array of <c>AppGenAIContent</c> rows.</param>
    /// <param name="holdoutPath">The testing questions (JSON Lines with a <c>query</c>); traces asking them are dropped.</param>
    /// <param name="questionsPath">The training questions; when given, only traces asking one of them are kept, and the candidate takes its ID, category, and split.</param>
    /// <exception cref="ScriptException">A file cannot be read or does not have the expected shape.</exception>
    public static List<JsonObject> Transform(string rawPath, string holdoutPath, string? questionsPath = null)
    {
        var rawRows = ReadJson(rawPath) as JsonArray ?? throw new ScriptException($"{rawPath} must hold a JSON array of trace rows.");
        var holdout = HoldoutPrompts(holdoutPath);
        var questions = TrainingQuestions(questionsPath);

        // Each tool-loop pass is its own row; keep the final pass, whose input holds the whole turn.
        var finalPasses = new OrderedDictionary<string, TracePass>(StringComparer.Ordinal);
        foreach (var node in rawRows)
        {
            var row = node as JsonObject ?? throw new ScriptException($"{rawPath} must hold one JSON object per trace row.");
            var traceId = IsTruthy(Get(row, "TraceId")) ? Str(Get(row, "TraceId")) : "";
            var output = Messages(Get(row, "OutputMessages"));
            if (traceId.Length == 0 || HasToolCall(output))
            {
                continue;
            }

            var time = row.TryGetPropertyValue("TimeGenerated", out var generated) ? Str(generated) : "";
            var pass = new TracePass(traceId, row, Messages(Get(row, "InputMessages")), output, time);
            if (!finalPasses.TryGetValue(traceId, out var current) || Rank(pass, current) > 0)
            {
                finalPasses[traceId] = pass;
            }
        }

        var candidates = new OrderedDictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var pass in finalPasses.Values.OrderBy(pass => pass.Time, CodePointOrder))
        {
            var query = LastText(pass.Input, "user");
            var response = LastText(pass.Output, "assistant");
            if (query.Length == 0 || response.Length == 0 || holdout.Contains(Normalized(query)))
            {
                continue;
            }

            var promptKey = Normalized(query);
            var question = questions.GetValueOrDefault(promptKey);
            if (questions.Count > 0 && question is null)
            {
                continue;
            }

            var messages = ChatMessages([.. pass.Input, .. pass.Output]);
            candidates[promptKey] = new JsonObject
            {
                ["trace_id"] = pass.TraceId,
                ["timestamp"] = Copy(Get(pass.Row, "TimeGenerated")),
                ["model"] = Copy(Get(pass.Row, "ModelName")),
                ["query"] = query,
                ["response"] = response,
                ["messages"] = new JsonArray([.. messages]),
                ["tools_called"] = new JsonArray([.. messages.SelectMany(ToolCalls).Select(call => Copy(call["function"]!["name"]))]),
                ["question_id"] = QuestionValue(question, "id"),
                ["category"] = QuestionValue(question, "category"),
                ["split"] = QuestionValue(question, "split"),
                ["query_sha256"] = Sha256(promptKey),
                ["response_sha256"] = Sha256(response),
            };
        }

        return [.. candidates.Values
            .OrderBy(row => IsTruthy(row["timestamp"]) ? Str(row["timestamp"]) : "", CodePointOrder)
            .ThenBy(row => (string)row["trace_id"]!, CodePointOrder)];
    }

    /// <summary>
    /// The review sheet for <paramref name="candidates"/>: one row each, not yet accepted, with every check unticked
    /// and the question's category and split pre-filled.
    /// </summary>
    public static List<JsonObject> ReviewTemplate(IEnumerable<JsonObject> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        return
        [
            .. candidates.Select(row => new JsonObject
            {
                ["trace_id"] = Copy(Field(row, "trace_id", "A candidate")),
                ["question_id"] = CopyOr(row, "question_id", ""),
                ["accepted"] = false,
                ["split"] = CopyOr(row, "split", ""),
                ["category"] = CopyOr(row, "category", ""),
                ["rubric_score"] = null,
                ["hard_gates"] = new JsonObject(RequiredGates.Select(gate => KeyValuePair.Create(gate, (JsonNode?)false))),
                ["review_reason"] = "",
                ["query_preview"] = Prefix(Text(row, "query", "A candidate"), 160),
                ["tools_called"] = CopyOr(row, "tools_called", new JsonArray()),
            }),
        ];
    }

    /// <summary>
    /// Checks the review and builds the fine-tuning data from the accepted candidates: the training instructions as
    /// the system message, then the candidate's turn with each tool result right after its call.
    /// </summary>
    /// <param name="candidatesPath">The candidates <see cref="Transform"/> wrote.</param>
    /// <param name="reviewPath">The completed review sheet.</param>
    /// <param name="holdoutPath">The testing questions, which no accepted trace may ask.</param>
    /// <param name="scopePath">The review rules, <c>data/fine-tuning-review.json</c>.</param>
    /// <param name="instructionPath">The teacher's instructions, used as the system message.</param>
    /// <param name="teacherVersion">The agent version that wrote the answers; the review rules' version when null or empty.</param>
    /// <param name="teacherModel">The model behind that version; the review rules' model when null or empty.</param>
    /// <param name="tools">The tool definitions to attach to every row (with <c>parallel_tool_calls</c>); none when null or empty.</param>
    /// <exception cref="ScriptException">The review breaks a rule (the message says which, as the Python script did), or a file is malformed.</exception>
    public static CuratedDataset Curate(
        string candidatesPath,
        string reviewPath,
        string holdoutPath,
        string scopePath,
        string instructionPath,
        string? teacherVersion = null,
        string? teacherModel = null,
        JsonArray? tools = null)
    {
        var candidates = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var row in ReadJsonLines(candidatesPath))
        {
            var id = Field(row, "trace_id", "A candidate");
            if (id is JsonObject or JsonArray)
            {
                throw new ScriptException("A candidate's trace_id must be text.");
            }

            // A review's trace_id is text, so only text IDs can ever match one.
            if (AsString(id) is { } text)
            {
                candidates[text] = row;
            }
        }

        var reviews = ReadJsonLines(reviewPath);
        var holdout = HoldoutPrompts(holdoutPath);
        var scope = ReadJson(scopePath) as JsonObject ?? throw new ScriptException($"{scopePath} must hold a JSON object.");
        if (Field(scope, "required_checks", scopePath) is not JsonArray checks
            || !checks.Select(AsString).SequenceEqual<string?>(RequiredGates))
        {
            throw new ScriptException("Review rules list different required checks than the curation code.");
        }

        var minimumScore = ToFloat(Field(scope, "minimum_review_score", scopePath), "minimum_review_score");
        var systemPrompt = Strip(ReadText(instructionPath));
        var accepted = new List<(JsonObject Candidate, JsonObject Review)>();
        var seenReviews = new HashSet<string>(StringComparer.Ordinal);
        foreach (var review in reviews)
        {
            var traceId = IsTruthy(Get(review, "trace_id")) ? Str(Get(review, "trace_id")) : "";
            if (!seenReviews.Add(traceId))
            {
                throw new ScriptException($"Duplicate review for trace {traceId}.");
            }

            if (!IsTruthy(Get(review, "accepted")))
            {
                continue;
            }

            if (!candidates.TryGetValue(traceId, out var candidate))
            {
                throw new ScriptException($"Accepted trace {traceId} is not in the candidate file.");
            }

            if (Number(Get(review, "rubric_score")) is not { } score || score.Value < minimumScore)
            {
                throw new ScriptException($"Accepted trace {traceId} does not meet review score {FloatStr(minimumScore)}.");
            }

            var gates = Get(review, "hard_gates");
            if (IsTruthy(gates) && gates is not JsonObject)
            {
                throw new ScriptException($"Accepted trace {traceId} needs hard_gates as an object.");
            }

            var failed = RequiredGates.Where(gate => Get(gates, gate)?.GetValueKind() != JsonValueKind.True).ToList();
            if (failed.Count > 0)
            {
                throw new ScriptException($"Accepted trace {traceId} failed gates: {string.Join(", ", failed)}");
            }

            if (!IsString(Get(review, "split"), "train") && !IsString(Get(review, "split"), "validation"))
            {
                throw new ScriptException($"Accepted trace {traceId} must select train or validation split.");
            }

            if (holdout.Contains(Normalized(Text(candidate, "query", CandidateName(candidate)))))
            {
                throw new ScriptException($"Accepted trace {traceId} overlaps the testing questions.");
            }

            accepted.Add((candidate, review));
        }

        var prompts = accepted.Select(pair => Normalized(Text(pair.Candidate, "query", CandidateName(pair.Candidate)))).ToList();
        if (prompts.Distinct(StringComparer.Ordinal).Count() != prompts.Count)
        {
            throw new ScriptException("Accepted traces contain duplicate prompts.");
        }

        var trainPairs = accepted.Where(pair => IsString(pair.Review["split"], "train")).ToList();
        var validationPairs = accepted.Where(pair => IsString(pair.Review["split"], "validation")).ToList();
        var minimumTrain = ToInt(Field(scope, "minimum_training_examples", scopePath), "minimum_training_examples");
        var minimumValidation = ToInt(Field(scope, "minimum_validation_examples", scopePath), "minimum_validation_examples");
        if (trainPairs.Count < minimumTrain || validationPairs.Count < minimumValidation)
        {
            throw new ScriptException(
                $"Need at least {minimumTrain} train and {minimumValidation} validation traces; found {trainPairs.Count} and {validationPairs.Count}.");
        }

        var coverage = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (candidate, review) in trainPairs)
        {
            // Python counted any value but then failed to sort mixed key types, so a category must be text here.
            var category = AsString(Field(review, "category", $"The review of trace {Str(candidate["trace_id"])}"))
                ?? throw new ScriptException($"Accepted trace {Str(candidate["trace_id"])} needs a text category.");
            coverage[category] = coverage.GetValueOrDefault(category) + 1;
        }

        var missingCoverage = new List<string>();
        var minimums = Field(scope, "minimum_per_category", scopePath) as JsonObject
            ?? throw new ScriptException($"{scopePath} needs minimum_per_category as an object.");
        foreach (var (category, minimumValue) in minimums)
        {
            var minimum = Number(minimumValue) ?? throw new ScriptException($"minimum_per_category.{category} must be a number.");
            var count = coverage.GetValueOrDefault(category);
            if (count < minimum.Value)
            {
                var shortfall = minimum.IsInt
                    ? ((long)minimum.Value - count).ToString(CultureInfo.InvariantCulture)
                    : FloatStr(minimum.Value - count);
                missingCoverage.Add($"{Repr(category)}: {shortfall}");
            }
        }

        if (missingCoverage.Count > 0)
        {
            throw new ScriptException($"Training coverage is incomplete: {{{string.Join(", ", missingCoverage)}}}");
        }

        var examples = accepted.Select(pair => new JsonObject
        {
            ["trace_id"] = Copy(pair.Candidate["trace_id"]),
            ["timestamp"] = Copy(Field(pair.Candidate, "timestamp", CandidateName(pair.Candidate))),
            ["model"] = Copy(Field(pair.Candidate, "model", CandidateName(pair.Candidate))),
            ["query_sha256"] = Copy(Field(pair.Candidate, "query_sha256", CandidateName(pair.Candidate))),
            ["response_sha256"] = Copy(Field(pair.Candidate, "response_sha256", CandidateName(pair.Candidate))),
            ["split"] = Copy(pair.Review["split"]),
            ["category"] = Copy(Field(pair.Review, "category", $"The review of trace {Str(pair.Candidate["trace_id"])}")),
            ["rubric_score"] = Copy(pair.Review["rubric_score"]),
            ["review_reason"] = CopyOr(pair.Review, "review_reason", ""),
        }).ToList();
        var provenance = new JsonObject
        {
            ["generated_at"] = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture),
            ["source"] = "Application Insights AppGenAIContent",
            ["teacher_agent_version"] = string.IsNullOrEmpty(teacherVersion) ? Copy(Field(scope, "teacher_agent_version", scopePath)) : teacherVersion,
            ["teacher_model"] = string.IsNullOrEmpty(teacherModel) ? Copy(Field(scope, "teacher_model", scopePath)) : teacherModel,
            ["student_base_model"] = Copy(Field(scope, "student_base_model", scopePath)),
            ["never_train_on"] = Copy(Field(scope, "never_train_on", scopePath)),
            ["instruction_sha256"] = Sha256(systemPrompt),
            ["train_count"] = trainPairs.Count,
            ["validation_count"] = validationPairs.Count,
            ["tool_call_examples"] = accepted.Count(pair => IsTruthy(Get(pair.Candidate, "tools_called"))),
            ["coverage"] = new JsonObject(coverage
                .OrderBy(pair => pair.Key, CodePointOrder)
                .Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value))),
            ["examples"] = new JsonArray([.. examples.OrderBy(row => (string)row["trace_id"]!, CodePointOrder)]),
        };

        List<JsonObject> SftRows(List<(JsonObject Candidate, JsonObject Review)> pairs) =>
            [.. pairs.OrderBy(pair => (string)pair.Candidate["trace_id"]!, CodePointOrder).Select(pair => SftRow(pair.Candidate, systemPrompt, tools))];

        return new CuratedDataset(SftRows(trainPairs), SftRows(validationPairs), provenance);
    }

    /// <summary>Writes one <c>json.dumps(row)</c> line per row; no rows gives an empty file.</summary>
    public static void WriteJsonLines(string path, IEnumerable<JsonObject> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.Append(PythonJson.Dumps(row)).Append('\n');
        }

        WriteText(path, text.ToString());
    }

    /// <summary>Writes <c>json.dumps(value, indent=2)</c> and a final newline, as the provenance file.</summary>
    public static void WriteJson(string path, JsonNode value) => WriteText(path, DumpsIndented(value) + "\n");

    private static int Rank(TracePass pass, TracePass current) =>
        pass.Input.Count != current.Input.Count ? pass.Input.Count.CompareTo(current.Input.Count) : Compare(pass.Time, current.Time);

    private static HashSet<string> HoldoutPrompts(string path) =>
        [.. ReadJsonLines(path).Select(row => Normalized(Text(row, "query", $"A question in {path}")))];

    private static Dictionary<string, JsonObject> TrainingQuestions(string? path)
    {
        var questions = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var row in path is null ? [] : ReadJsonLines(path))
        {
            questions[Normalized(Text(row, "query", $"A question in {path}"))] = row;
        }

        return questions;
    }

    private static JsonNode? QuestionValue(JsonObject? question, string key) => question is null ? "" : CopyOr(question, key, "");

    // The JSON text of a trace's message list; Python's _messages().
    private static List<JsonObject> Messages(JsonNode? raw)
    {
        if (!IsTruthy(raw))
        {
            return [];
        }

        var text = AsString(raw) ?? throw new ScriptException("Trace message content must be JSON text.");
        if (ParseJson(text, "Trace message content") is not JsonArray messages)
        {
            throw new ScriptException("Trace message content must be a JSON array.");
        }

        return [.. messages.Select(message => message as JsonObject ?? throw new ScriptException("Each trace message must be a JSON object."))];
    }

    // message.get("parts", []), where every part must be an object.
    private static IEnumerable<JsonObject> Parts(JsonObject message)
    {
        if (!message.TryGetPropertyValue("parts", out var parts))
        {
            return [];
        }

        return parts is JsonArray array
            ? array.Select(part => part as JsonObject ?? throw new ScriptException("Each trace message part must be a JSON object."))
            : throw new ScriptException("Trace message parts must be a JSON array.");
    }

    private static string MessageText(JsonObject message)
    {
        var text = Parts(message)
            .Where(part => IsString(Get(part, "type"), "text") && IsTruthy(Get(part, "content")))
            .Select(part => Str(part["content"]));
        return Strip(string.Join('\n', text));
    }

    // The text of the last message with this role that has any.
    private static string LastText(List<JsonObject> messages, string role) =>
        messages.Where(message => IsString(Get(message, "role"), role)).Select(MessageText).ToList().LastOrDefault(text => text.Length > 0) ?? "";

    private static bool HasToolCall(List<JsonObject> messages) =>
        messages.Any(message => Parts(message).Any(part => IsString(Get(part, "type"), "tool_call")));

    private static IEnumerable<JsonObject> ToolCalls(JsonObject message) =>
        Get(message, "tool_calls") is JsonArray calls ? calls.Cast<JsonObject>() : [];

    // Expands the model's `multi_tool_use.parallel` wrapper into the real tool calls it holds.
    private static List<(JsonNode? Name, JsonNode? Arguments)> UnwrapParallel(JsonObject part)
    {
        if (!IsString(Get(part, "name"), "multi_tool_use.parallel"))
        {
            return [(Field(part, "name", "A tool call"), Get(part, "arguments"))];
        }

        var arguments = IsTruthy(Get(part, "arguments")) ? Get(part, "arguments") : new JsonObject();
        if (AsString(arguments) is { } text)
        {
            arguments = ParseJson(text, "A multi_tool_use.parallel argument string");
        }

        var wrapper = arguments as JsonObject ?? throw new ScriptException("The multi_tool_use.parallel arguments must be a JSON object.");
        var uses = wrapper.TryGetPropertyValue("tool_uses", out var listed) ? listed : new JsonArray();
        return
        [
            .. (uses as JsonArray ?? throw new ScriptException("multi_tool_use.parallel needs tool_uses as a JSON array.")).Select(use =>
            {
                var call = use as JsonObject ?? throw new ScriptException("Each multi_tool_use.parallel tool use must be a JSON object.");
                var recipient = AsString(Field(call, "recipient_name", "A multi_tool_use.parallel tool use"))
                    ?? throw new ScriptException("A multi_tool_use.parallel recipient_name must be text.");
                var name = recipient.StartsWith("functions.", StringComparison.Ordinal) ? recipient["functions.".Length..] : recipient;
                return ((JsonNode?)name, call.TryGetPropertyValue("parameters", out var parameters) ? parameters : new JsonObject());
            }),
        ];
    }

    // Converts OpenTelemetry GenAI messages to fine-tuning chat messages, from the last user turn on.
    private static List<JsonObject> ChatMessages(List<JsonObject> conversation)
    {
        var converted = new List<JsonObject>();
        var pending = new List<JsonNode?>();
        var issued = 0;
        foreach (var message in conversation)
        {
            var role = Get(message, "role");
            if (IsString(role, "user"))
            {
                converted.Add(new JsonObject { ["role"] = "user", ["content"] = MessageText(message) });
            }
            else if (IsString(role, "assistant"))
            {
                var calls = new List<JsonObject>();
                foreach (var part in Parts(message).Where(part => IsString(Get(part, "type"), "tool_call")))
                {
                    foreach (var (name, arguments) in UnwrapParallel(part))
                    {
                        // Agent Framework doesn't always record call IDs; results then pair with calls in order.
                        issued++;
                        var callId = Equal(name, Get(part, "name")) && IsTruthy(Get(part, "id")) ? Copy(Get(part, "id")) : $"call_{issued}";
                        pending.Add(Copy(callId));
                        calls.Add(new JsonObject
                        {
                            ["id"] = callId,
                            ["type"] = "function",
                            ["function"] = new JsonObject
                            {
                                ["name"] = Copy(name),
                                ["arguments"] = AsText(IsTruthy(arguments) ? arguments : new JsonObject()),
                            },
                        });
                    }
                }

                if (calls.Count > 0)
                {
                    // Fine-tuning rejects null content; tool-call turns carry only the calls.
                    converted.Add(new JsonObject { ["role"] = "assistant", ["tool_calls"] = new JsonArray([.. calls]) });
                }
                else if (MessageText(message) is { Length: > 0 } text && pending.Count == 0)
                {
                    converted.Add(new JsonObject { ["role"] = "assistant", ["content"] = text });
                }
            }
            else if (IsString(role, "tool"))
            {
                foreach (var part in Parts(message))
                {
                    if (!IsString(Get(part, "type"), "tool_call_response") || pending.Count == 0)
                    {
                        continue;
                    }

                    // A result whose ID matches no pending call answers the oldest one.
                    var index = pending.FindIndex(id => Equal(id, Get(part, "id")));
                    var callId = index >= 0 ? Copy(Get(part, "id")) : pending[0];
                    pending.RemoveAt(Math.Max(index, 0));
                    converted.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = callId,
                        ["content"] = AsText(part.TryGetPropertyValue("response", out var response) ? response : ""),
                    });
                }
            }
        }

        var lastUser = converted.FindLastIndex(row => IsString(row["role"], "user"));
        return converted[Math.Max(lastUser, 0)..];
    }

    private static JsonObject SftRow(JsonObject candidate, string systemPrompt, JsonArray? tools)
    {
        var stored = Get(candidate, "messages");
        List<JsonObject> turn = IsTruthy(stored)
            ? [.. (stored as JsonArray ?? throw new ScriptException($"{CandidateName(candidate)} needs messages as a JSON array."))
                .Select(message => message as JsonObject ?? throw new ScriptException($"{CandidateName(candidate)} has a message that is not a JSON object."))]
            :
            [
                new JsonObject { ["role"] = "user", ["content"] = Copy(Field(candidate, "query", CandidateName(candidate))) },
                new JsonObject { ["role"] = "assistant", ["content"] = Copy(Field(candidate, "response", CandidateName(candidate))) },
            ];
        var messages = new List<JsonObject> { new() { ["role"] = "system", ["content"] = systemPrompt } };
        messages.AddRange(ResultsFollowCalls([.. turn.Select(WithoutCallContent)]));
        var row = new JsonObject { ["messages"] = new JsonArray([.. messages]) };
        if (tools is { Count: > 0 })
        {
            row["tools"] = tools.DeepClone();
            row["parallel_tool_calls"] = true;
        }

        return row;
    }

    // A copy of the message; a message with tool calls loses its content.
    private static JsonObject WithoutCallContent(JsonObject message)
    {
        var copy = new JsonObject();
        foreach (var (key, value) in message)
        {
            if (key != "content" || !IsTruthy(Get(message, "tool_calls")))
            {
                copy[key] = Copy(value);
            }
        }

        return copy;
    }

    // Drops assistant text sent while tool calls still await results; fine-tuning needs results right after calls.
    private static List<JsonObject> ResultsFollowCalls(List<JsonObject> messages)
    {
        var kept = new List<JsonObject>();
        var pending = new List<JsonNode?>();
        foreach (var message in messages)
        {
            var role = Field(message, "role", "A candidate message");
            var calls = Get(message, "tool_calls");
            if (IsString(role, "assistant") && !IsTruthy(calls) && pending.Count > 0)
            {
                continue;
            }

            if (IsTruthy(calls))
            {
                pending = [];
                foreach (var call in calls as JsonArray ?? throw new ScriptException("A candidate message needs tool_calls as a JSON array."))
                {
                    var id = Field(call as JsonObject ?? throw new ScriptException("Each tool call must be a JSON object."), "id", "A tool call");
                    if (!pending.Any(seen => Equal(seen, id)))
                    {
                        pending.Add(id);
                    }
                }
            }
            else if (IsString(role, "tool"))
            {
                pending.RemoveAll(id => Equal(id, Get(message, "tool_call_id")));
            }

            kept.Add(message);
        }

        return kept;
    }

    // Python's _as_text(): text as is, anything else as json.dumps(value, ensure_ascii=False).
    private static string AsText(JsonNode? value) => AsString(value) ?? PythonJson.Dumps(value, ensureAscii: false);

    // row[key], which must be text.
    private static string Text(JsonObject row, string key, string owner) =>
        AsString(Field(row, key, owner)) ?? throw new ScriptException($"{owner} needs \"{key}\" as text.");

    private static string CandidateName(JsonObject candidate) => $"Candidate {Str(Get(candidate, "trace_id"))}";

    // hashlib.sha256(text.encode("utf-8")).hexdigest(), with no line-ending changes.
    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(text)));

    private sealed record TracePass(string TraceId, JsonObject Row, List<JsonObject> Input, List<JsonObject> Output, string Time);
}
