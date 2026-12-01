// Scoring rounds for src/scripts/score-version.cs: `#:include _lib/ScoreRounds.cs` next to _common/ConsoleOutput.cs,
// with the ContosoTravel.Agent.Tools `#:project` directive (for PythonJson).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Scripts;

/// <summary>The scoring setup in <c>src/agent/eval.yaml</c> that <c>score_version.py</c> read.</summary>
/// <param name="AgentName">The hosted agent to score (<c>agent.name</c>).</param>
/// <param name="Judge">The deployment that runs the scorecard (<c>options.eval_model</c>).</param>
/// <param name="EvaluatorName">The scorecard evaluator (<c>evaluators[0].name</c>).</param>
/// <param name="EvaluatorVersion">The locked scorecard version (<c>evaluators[0].version</c>).</param>
/// <param name="DatasetPath">The testing questions (<c>dataset.local_uri</c>, relative to <c>eval.yaml</c>).</param>
/// <param name="MaxSamples">How many rows to score (<c>max_samples</c>, else <c>options.max_samples</c>); null for all.</param>
public sealed record EvalSettings(string AgentName, string Judge, string EvaluatorName, string EvaluatorVersion, string DatasetPath, int? MaxSamples);

/// <summary>
/// The pure parts of <c>score-version.cs</c>, a port of <c>src/scripts/score_version.py</c> plus the round bookkeeping
/// that <c>scripts/07-score.sh run</c> did with <c>jq</c>: the eval and run requests, the status lines, the round
/// names <c>ct-&lt;label&gt;-&lt;stamp&gt;-r&lt;N&gt;</c>, and the lines of <c>runs.jsonl</c>.
/// </summary>
public static class ScoreRounds
{
    private static readonly HashSet<string> TerminalStatuses = ["completed", "failed", "canceled", "cancelled"];

    /// <summary>True once an eval run has finished, whether it completed or not.</summary>
    public static bool IsTerminal(string? status) => status is not null && TerminalStatuses.Contains(status);

    /// <summary>Reads the scoring setup from <c>yaml.safe_load(eval.yaml)</c>.</summary>
    /// <param name="settings">The loaded YAML document.</param>
    /// <param name="configDirectory">The folder of <c>eval.yaml</c>, which <c>dataset.local_uri</c> is relative to.</param>
    /// <exception cref="ScriptException">A value is missing, or <c>max_samples</c> is not a whole number.</exception>
    public static EvalSettings ReadSettings(JsonNode? settings, string configDirectory)
    {
        ArgumentNullException.ThrowIfNull(configDirectory);
        var root = settings as JsonObject ?? throw new ScriptException("src/agent/eval.yaml must hold a mapping.");
        var options = Get(root, "options") as JsonObject;
        var evaluator = (Get(root, "evaluators") as JsonArray)?.FirstOrDefault() as JsonObject;
        return new EvalSettings(
            AgentName: Required(Get(Get(root, "agent"), "name"), "agent.name"),
            Judge: Required(Get(options, "eval_model"), "options.eval_model"),
            EvaluatorName: Required(Get(evaluator, "name"), "evaluators[0].name"),
            EvaluatorVersion: Required(Get(evaluator, "version"), "evaluators[0].version"),
            DatasetPath: Path.GetFullPath(Path.Combine(configDirectory, Required(Get(Get(root, "dataset"), "local_uri"), "dataset.local_uri"))),
            MaxSamples: MaxSamples(Get(root, "max_samples"), "max_samples") ?? MaxSamples(Get(options, "max_samples"), "options.max_samples"));
    }

    /// <summary>The rows to score: Python's <c>rows[:max_samples or len(rows)]</c>, so a negative limit leaves out rows at the end.</summary>
    public static IReadOnlyList<JsonObject> SelectRows(IReadOnlyList<JsonObject> rows, int? maxSamples)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var count = maxSamples switch
        {
            null => rows.Count,
            >= 0 => Math.Min(maxSamples.Value, rows.Count),
            _ => Math.Max(0, rows.Count + maxSamples.Value),
        };
        return [.. rows.Take(count)];
    }

    /// <summary>
    /// The <c>POST /openai/v1/evals</c> body: every key of the first row as a string field of the item schema
    /// (<c>query</c> required), and the locked scorecard as the only testing criterion. <paramref name="judgeParameter"/>
    /// names the initialization parameter that takes the judge deployment (see <see cref="JudgeParameter"/>).
    /// </summary>
    public static JsonObject EvaluationBody(string name, EvalSettings settings, IReadOnlyList<JsonObject> rows, string judgeParameter = "model")
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            throw new ScriptException($"{settings.DatasetPath} has no questions to score.");
        }

        var properties = new JsonObject();
        foreach (var (key, _) in rows[0])
        {
            properties[key] = new JsonObject { ["type"] = "string" };
        }

        return new JsonObject
        {
            ["name"] = name,
            ["data_source_config"] = new JsonObject
            {
                ["type"] = "custom",
                ["item_schema"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = properties,
                    ["required"] = new JsonArray((JsonNode?)"query"),
                },
                ["include_sample_schema"] = true,
            },
            ["testing_criteria"] = new JsonArray((JsonNode?)new JsonObject
            {
                ["type"] = "azure_ai_evaluator",
                ["name"] = settings.EvaluatorName,
                ["evaluator_name"] = settings.EvaluatorName,
                ["evaluator_version"] = settings.EvaluatorVersion,
                ["initialization_parameters"] = new JsonObject { [judgeParameter] = settings.Judge },
                ["data_mapping"] = new JsonObject { ["query"] = "{{item.query}}", ["response"] = "{{sample.output_items}}" },
            }),
        };
    }

    /// <summary>
    /// The initialization parameter of a rubric evaluator that takes the judge deployment: <c>deployment_name</c> when
    /// its definition declares that one (hand-written rubrics), else <c>model</c> (Rubric Evaluator drafts).
    /// </summary>
    /// <param name="evaluator">The evaluator version as the service returned it.</param>
    public static string JudgeParameter(JsonObject evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        var parameters = (evaluator["definition"] as JsonObject)?["init_parameters"] as JsonObject;
        var declared = ((parameters?["required"] as JsonArray) ?? [])
            .Concat((parameters?["properties"] as JsonObject)?.Select(pair => (JsonNode?)pair.Key) ?? [])
            .OfType<JsonValue>()
            .Where(value => value.GetValueKind() == JsonValueKind.String)
            .Select(value => value.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);
        return declared.Contains("deployment_name") && !declared.Contains("model") ? "deployment_name" : "model";
    }

    /// <summary>
    /// The <c>POST /openai/v1/evals/{id}/runs</c> body: every row sent to the hosted agent pinned at exactly
    /// <paramref name="version"/>, one user message with the row's <c>query</c> each.
    /// </summary>
    public static JsonObject RunBody(string name, EvalSettings settings, IReadOnlyList<JsonObject> rows, string version)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(rows);
        return new JsonObject
        {
            ["name"] = name,
            ["data_source"] = new JsonObject
            {
                ["type"] = "azure_ai_target_completions",
                ["source"] = new JsonObject
                {
                    ["type"] = "file_content",
                    ["content"] = new JsonArray([.. rows.Select(row => (JsonNode?)new JsonObject { ["item"] = row.DeepClone() })]),
                },
                ["input_messages"] = new JsonObject
                {
                    ["type"] = "template",
                    ["template"] = new JsonArray((JsonNode?)new JsonObject
                    {
                        ["type"] = "message",
                        ["role"] = "user",
                        ["content"] = new JsonObject { ["type"] = "input_text", ["text"] = "{{item.query}}" },
                    }),
                },
                ["target"] = new JsonObject { ["type"] = "azure_ai_agent", ["name"] = settings.AgentName, ["version"] = version },
            },
        };
    }

    /// <summary><c>Run status: {status}</c>, with <c> (n passed, n failed, n errored)</c> once the run reports counts (<c>None</c> for a missing count).</summary>
    public static string StatusLine(JsonObject run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var counts = run["result_counts"] as JsonObject;
        var done = counts is null ? "" : $" ({Str(counts["passed"])} passed, {Str(counts["failed"])} failed, {Str(counts["errored"])} errored)";
        return $"Run status: {Str(run["status"])}{done}";
    }

    /// <summary>The line <c>score_version.py</c> printed when a run finished: <c>json.dumps({"eval_id", "run_id", "report_url"})</c>.</summary>
    public static string ResultLine(string evalId, string runId, string? reportUrl) =>
        PythonJson.Dumps(new JsonObject { ["eval_id"] = evalId, ["run_id"] = runId, ["report_url"] = reportUrl });

    /// <summary>How many rounds <paramref name="label"/> already has in <c>runs.jsonl</c>; the next round is this plus one.</summary>
    public static int PreviousRounds(IEnumerable<JsonObject> runs, string label)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return runs.Count(run => run["label"] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() == label);
    }

    /// <summary>The eval and run name of one round: <c>ct-&lt;label&gt;-&lt;yyyyMMddTHHmmssZ&gt;-r&lt;round&gt;</c>.</summary>
    /// <remarks>All rounds of one scoring command share <paramref name="startedAt"/>; <paramref name="round"/> counts across commands.</remarks>
    public static string RunName(string label, DateTimeOffset startedAt, int round) =>
        $"ct-{label}-{startedAt.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)}-r{round.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>One line of <c>runs.jsonl</c>: <c>{"label", "version", "eval_id", "run_id", "name"}</c>, which <c>compare-scores.cs</c> reads.</summary>
    public static JsonObject RunsLine(string label, string version, string evalId, string runId, string name) => new()
    {
        ["label"] = label,
        ["version"] = version,
        ["eval_id"] = evalId,
        ["run_id"] = runId,
        ["name"] = name,
    };

    private static JsonNode? Get(JsonNode? node, string key) => node is JsonObject obj ? obj[key] : null;

    // A string, or a number written as Python's str() writes it (version: 2 and version: '2' both give "2").
    private static string Required(JsonNode? node, string name) => node is JsonValue value && value.GetValueKind() is JsonValueKind.String or JsonValueKind.Number
        ? Str(value)
        : throw new ScriptException($"src/agent/eval.yaml needs {name}.");

    // Python's `settings.get(key) or ...`: a missing, null, or zero value falls through to the next one.
    private static int? MaxSamples(JsonNode? node, string name)
    {
        if (node is null || (node is JsonValue value && (value.GetValueKind() is JsonValueKind.Null or JsonValueKind.False || PythonJson.Dumps(value) == "0")))
        {
            return null;
        }

        return node is JsonValue number && number.GetValueKind() == JsonValueKind.Number && int.TryParse(number.ToJsonString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var count)
            ? count
            : throw new ScriptException($"src/agent/eval.yaml {name} must be a whole number.");
    }

    private static string Str(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        _ => PythonJson.Dumps(node),
    };
}
