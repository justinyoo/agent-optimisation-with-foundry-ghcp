// Question runs for src/scripts/run-questions.cs: `#:include _lib/QuestionRuns.cs` next to _lib/PyStatistics.cs and
// _common/ConsoleOutput.cs, with the ContosoTravel.Shared and ContosoTravel.Agent.Tools `#:project` directives.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>
/// The pure parts of <c>run-questions.cs</c>, a port of <c>src/scripts/run_questions.py</c>: reading the answer from
/// the output of <c>azd ai agent invoke --output raw</c>, the result rows, the progress lines, and the per-level
/// summary table, with the keys, order, and number formats of the Python script.
/// </summary>
public static class QuestionRuns
{
    private static readonly HashSet<string> FinalEvents = ["response.completed", "response.failed", "response.incomplete"];
    private static readonly string[] GroupOrder = ["easy", "medium", "hard"];

    /// <summary>
    /// The final Responses payload in the raw output of <c>azd ai agent invoke --output raw</c> (HTTP headers, then a
    /// server-sent event stream), or null when the agent did not complete an answer.
    /// </summary>
    /// <remarks>
    /// Python's <c>parse_payload</c>: the <c>response</c> of the last <c>response.completed</c>,
    /// <c>response.failed</c>, or <c>response.incomplete</c> event counts, and only when its status is
    /// <c>completed</c>. Without such an event, the text from the first <c>{</c> to the last <c>}</c> is read as one
    /// JSON object (a non-streamed response). Lines end at CR, LF, or CRLF, as in the event stream format.
    /// </remarks>
    public static JsonElement? ParsePayload(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        JsonElement? final = null;
        var sawFinal = false;
        foreach (var line in text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal) || TryParse(line[5..].Trim()) is not { ValueKind: JsonValueKind.Object } payload)
            {
                continue;
            }

            if (payload.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && FinalEvents.Contains(type.GetString()!))
            {
                final = payload.TryGetProperty("response", out var response) && response.ValueKind != JsonValueKind.Null ? response : null;
                sawFinal = final is not null;
            }
        }

        if (sawFinal)
        {
            return final is { ValueKind: JsonValueKind.Object } response
                && response.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String && status.GetString() == "completed"
                ? response
                : null;
        }

        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start && TryParse(text[start..(end + 1)]) is { ValueKind: JsonValueKind.Object } value ? value : null;
    }

    /// <summary>The fields of an answered question, in the order <c>run_questions.py</c> wrote them.</summary>
    /// <param name="seconds">The answer time, rounded with <see cref="Seconds"/>.</param>
    /// <param name="summary">The evidence summary of the final payload.</param>
    public static JsonObject Answered(double seconds, EvidenceSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var usage = summary.Usage;
        return new JsonObject
        {
            ["ok"] = true,
            ["seconds"] = seconds,
            ["outcome"] = summary.Outcome.Code,
            ["tools"] = new JsonArray([.. summary.ToolTimeline.Select(step => (JsonNode?)JsonValue.Create(step.Tool))]),
            ["cited_rules"] = new JsonArray([.. summary.Policy.CitedRuleIds.Select(rule => (JsonNode?)JsonValue.Create(rule))]),
            ["input_tokens"] = Or(usage["input_tokens"], usage["prompt_tokens"]),
            ["output_tokens"] = Or(usage["output_tokens"], usage["completion_tokens"]),
            ["total_tokens"] = usage["total_tokens"]?.DeepClone(),
            ["model"] = summary.Model,
            ["response_id"] = summary.ResponseId,
            ["answer"] = summary.Assistant,
        };
    }

    /// <summary>The fields of a question that got no answer: Python's <c>(error or output)[-600:].strip()</c>.</summary>
    /// <param name="seconds">The time until the command ended or timed out.</param>
    /// <param name="error">The command's stderr, or the timeout message.</param>
    /// <param name="output">The command's stdout, used when <paramref name="error"/> is empty.</param>
    public static JsonObject Failed(double seconds, string error, string output)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(output);
        return new JsonObject
        {
            ["ok"] = false,
            ["seconds"] = seconds,
            ["error"] = Strip(Tail(error.Length > 0 ? error : output, 600)),
        };
    }

    /// <summary>One line of the results file: the question, its group, family, repeat, version, and time, then <paramref name="result"/>.</summary>
    /// <param name="question">The question ID (<see cref="Question.Id"/>).</param>
    /// <param name="group">The level, or else the category (<see cref="Question.Group"/>).</param>
    /// <param name="family">The scenario family.</param>
    /// <param name="repeat">Which pass over the set, from 1.</param>
    /// <param name="version">The agent version asked.</param>
    /// <param name="askedAt">When the answer arrived.</param>
    /// <param name="result">The fields of <see cref="Answered"/> or <see cref="Failed"/>.</param>
    public static JsonObject Record(string question, string? group, string family, int repeat, string version, DateTimeOffset askedAt, JsonObject result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var record = new JsonObject
        {
            ["question"] = question,
            ["group"] = group,
            ["family"] = family,
            ["repeat"] = repeat,
            ["version"] = version,
            ["asked_at"] = IsoSeconds(askedAt),
        };
        foreach (var (key, value) in result)
        {
            record[key] = value?.DeepClone();
        }

        return record;
    }

    /// <summary>The progress line printed after each answer, such as <c>[  3/24] E-03         checked                 9.42s</c>.</summary>
    public static string Progress(int count, int total, JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var status = IsTrue(record["ok"]) ? Str(record["outcome"]) : "error";
        return $"[{count.ToString(CultureInfo.InvariantCulture),3}/{total.ToString(CultureInfo.InvariantCulture)}] {Str(record["question"]),-12} {status,-20} {Str(record["seconds"]),6}s";
    }

    /// <summary>
    /// The summary table: one row per group (easy, medium, hard, then any other in order of appearance) with questions
    /// asked, answered, errors, P50 and P95 seconds, average tokens and tool calls, and the outcomes, most common first.
    /// </summary>
    /// <remarks>Lines end with <c>\n</c>, and the text has no trailing newline.</remarks>
    public static string Report(IEnumerable<JsonObject> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var groups = new List<(string? Group, List<JsonObject> Rows)>();
        foreach (var record in records)
        {
            var group = Text(record["group"]);
            var index = groups.FindIndex(pair => pair.Group == group);
            if (index < 0)
            {
                groups.Add((group, [record]));
            }
            else
            {
                groups[index].Rows.Add(record);
            }
        }

        string[] headers = ["Group", "Asked", "Answered", "Errors", "P50 s", "P95 s", "Avg tokens", "Avg tool calls", "Outcomes"];
        ColumnAlign[] alignments = [ColumnAlign.Left, .. Enumerable.Repeat(ColumnAlign.Right, 7), ColumnAlign.Left];
        var rows = groups
            .OrderBy(pair => pair.Group is not null && Array.IndexOf(GroupOrder, pair.Group) is var position and >= 0 ? position : 9)
            .Select(pair => (IReadOnlyList<string?>)ReportRow(pair.Group, pair.Rows));
        return MarkdownTable.Render(headers, rows, alignments);
    }

    /// <summary>Python's <c>round(seconds, 2)</c> of an elapsed time.</summary>
    public static double Seconds(TimeSpan elapsed) => PyStatistics.Round(elapsed.TotalSeconds, 2);

    /// <summary>Python's <c>datetime.now(timezone.utc).isoformat(timespec="seconds")</c>, such as <c>2026-11-30T11:52:03+00:00</c>.</summary>
    public static string IsoSeconds(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);

    /// <summary>The file-name stamp <c>%Y%m%dT%H%M%SZ</c> in UTC, such as <c>20261130T115203Z</c>.</summary>
    public static string Stamp(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string?[] ReportRow(string? group, List<JsonObject> rows)
    {
        var answered = rows.Where(row => IsTrue(row["ok"])).ToList();
        var seconds = answered.Select(row => Number(row["seconds"]) ?? 0).ToList();
        var tokens = answered.Where(row => IsTruthy(row["total_tokens"])).Select(row => Number(row["total_tokens"]) ?? 0).ToList();
        var toolCounts = answered.Select(row => (row["tools"] as JsonArray)?.Count ?? 0).ToList();
        var outcomes = new List<(string Outcome, int Count)>();
        foreach (var outcome in answered.Select(row => Str(row["outcome"])))
        {
            var index = outcomes.FindIndex(pair => pair.Outcome == outcome);
            if (index < 0)
            {
                outcomes.Add((outcome, 1));
            }
            else
            {
                outcomes[index] = (outcome, outcomes[index].Count + 1);
            }
        }

        var p50 = PyStatistics.Percentile(seconds, 0.5);
        var p95 = PyStatistics.Percentile(seconds, 0.95);
        return
        [
            group ?? "None",
            rows.Count.ToString(CultureInfo.InvariantCulture),
            answered.Count.ToString(CultureInfo.InvariantCulture),
            (rows.Count - answered.Count).ToString(CultureInfo.InvariantCulture),
            p50 is { } fifty ? PyStatistics.Str(fifty) : "—",
            p95 is { } ninetyFive ? PyStatistics.Str(ninetyFive) : "—",
            tokens.Count > 0 ? Math.Round(PyStatistics.Mean(tokens), MidpointRounding.ToEven).ToString("F0", CultureInfo.InvariantCulture) : "—",
            toolCounts.Count > 0 ? MeanToolCalls(toolCounts) : "—",
            // Counter.most_common(): highest count first, ties in order of first appearance.
            string.Join(", ", outcomes.OrderByDescending(pair => pair.Count).Select(pair => $"{pair.Outcome} {pair.Count.ToString(CultureInfo.InvariantCulture)}")),
        ];
    }

    // round(statistics.mean(counts), 1): a whole mean stays an int ("2"), anything else is a float rounded to 0.1 ("2.2").
    private static string MeanToolCalls(List<int> counts)
    {
        var sum = counts.Sum();
        return sum % counts.Count == 0
            ? (sum / counts.Count).ToString(CultureInfo.InvariantCulture)
            : PyStatistics.Str(PyStatistics.Round(PyStatistics.Mean([.. counts.Select(count => (double)count)]), 1));
    }

    // Python's `a or b`: a when it is truthy, else b (which may be missing).
    private static JsonNode? Or(JsonNode? first, JsonNode? second) => (IsTruthy(first) ? first : second)?.DeepClone();

    private static JsonElement? TryParse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The last `count` code points, like Python's text[-count:].
    private static string Tail(string text, int count)
    {
        var start = text.Length;
        for (var taken = 0; taken < count && start > 0; taken++)
        {
            start--;
            if (start > 0 && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
            {
                start--;
            }
        }

        return text[start..];
    }

    // Python's str.strip(): Unicode whitespace plus the separators U+001C..U+001F.
    private static string Strip(string text) => text.Trim().Trim('\u001c', '\u001d', '\u001e', '\u001f').Trim();

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.True;

    private static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonObject obj => obj.Count > 0,
        JsonArray array => array.Count > 0,
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => Number(value) != 0,
            _ => false,
        },
        _ => false,
    };

    // Any JSON number as a double, whether it came from parsed JSON or from a C# int or double.
    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number
            ? value.TryGetValue(out double number) ? number : double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture)
            : null;

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    // Python's str() of a value in an f-string: None for null, the text of a string, and repr for a float the script
    // computed (a C# double); anything else as its JSON text.
    private static string Str(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when !value.TryGetValue(out JsonElement _) && value.TryGetValue(out double number) => PyStatistics.Str(number),
        _ => node.ToJsonString(),
    };
}
