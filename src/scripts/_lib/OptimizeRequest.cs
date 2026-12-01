// Agent Optimizer request for the file-based apps in src/scripts: `#:include _lib/OptimizeRequest.cs` next to
// _lib/PyYaml.cs, with the ContosoTravel.Agent.Tools `#:project` directive (for PythonJson).
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Scripts;

/// <summary>
/// The Agent Optimizer request that <c>scripts/10-optimize.sh submit</c> sends with
/// <c>azd ai agent optimize --config .eval-practice/request.yaml</c>: the request schema (not the removed
/// <c>eval.yaml</c> schema), trained on the 24 practice questions only.
/// </summary>
public static class OptimizeRequest
{
    /// <summary>The optimizer job's display name.</summary>
    public const string DisplayName = "contoso-travel-practice";

    /// <summary>The number of practice questions in the exploring set.</summary>
    public const int PracticeQuestions = 24;

    /// <summary>The rows of a JSON Lines question set whose <c>practice</c> value is truthy, as Python reads them.</summary>
    /// <exception cref="ScriptException">A line is not a JSON object.</exception>
    public static List<JsonObject> PracticeRows(string jsonLines)
    {
        ArgumentNullException.ThrowIfNull(jsonLines);
        var rows = new List<JsonObject>();
        foreach (var line in jsonLines.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonNode? row;
            try
            {
                row = JsonNode.Parse(line);
            }
            catch (JsonException ex)
            {
                throw new ScriptException($"A question row is not valid JSON: {ex.Message}");
            }

            if (row is not JsonObject question)
            {
                throw new ScriptException("A question row is not a JSON object.");
            }

            if (IsTruthy(question["practice"]))
            {
                rows.Add(question);
            }
        }

        return rows;
    }

    /// <summary>
    /// Builds the request with the keys in the order <c>yaml.safe_dump(request, sort_keys=False)</c> writes them.
    /// </summary>
    /// <param name="settings"><c>src/agent/eval.yaml</c>: <c>agent.name</c>, <c>evaluators</c>, and <c>options</c> (<c>optimization_model</c>, <c>max_candidates</c>, <c>eval_model</c>).</param>
    /// <param name="version">The agent version to optimize.</param>
    /// <param name="model">The model deployment that version uses.</param>
    /// <param name="instructions">The version's instructions (the starting system prompt).</param>
    /// <param name="practice">The practice questions, sent inline as test cases.</param>
    /// <exception cref="ScriptException">There are not exactly 24 practice questions, the instructions are empty, or a setting is missing.</exception>
    public static JsonObject Build(JsonObject settings, string version, string model, string instructions, IReadOnlyList<JsonObject> practice)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(practice);
        if (practice.Count != PracticeQuestions)
        {
            throw new ScriptException($"expected {PracticeQuestions} practice rows, found {practice.Count}");
        }

        if (string.IsNullOrWhiteSpace(instructions))
        {
            throw new ScriptException("baseline instructions must not be empty");
        }

        return new JsonObject
        {
            ["display_name"] = DisplayName,
            ["target_configuration"] = new JsonObject
            {
                ["type"] = "foundry_agent",
                ["name"] = Setting(settings, "agent", "name").DeepClone(),
                ["version"] = version,
            },
            ["optimization_model_configuration"] = new JsonObject { ["model"] = Setting(settings, "options", "optimization_model").DeepClone() },
            ["optimization_configuration"] = new JsonObject
            {
                ["type"] = "agent_optimization",
                ["agent_optimization_space"] = new JsonObject { ["target_attributes"] = new JsonArray("instructions") },
                ["baseline_agent_configuration"] = new JsonObject { ["system_prompt"] = instructions, ["current_model"] = model },
                ["candidate_search_configuration"] = new JsonObject { ["max_candidates"] = Setting(settings, "options", "max_candidates").DeepClone() },
                ["evaluation_configuration"] = new JsonObject
                {
                    ["training_set"] = new JsonObject
                    {
                        ["type"] = "target_completion",
                        ["source"] = new JsonObject
                        {
                            ["type"] = "inline",
                            ["test_cases"] = new JsonArray([.. practice.Select(row => row.DeepClone())]),
                        },
                    },
                    ["evaluators"] = Setting(settings, "evaluators").DeepClone(),
                    ["evaluation_model"] = new JsonObject { ["model"] = Setting(settings, "options", "eval_model").DeepClone() },
                },
            },
        };
    }

    /// <summary>The practice rows as JSON Lines, each like <c>json.dumps(row)</c> (ASCII escapes, <c>", "</c> and <c>": "</c>).</summary>
    public static string PracticeJsonLines(IEnumerable<JsonObject> practice) =>
        string.Concat(practice.Select(row => PythonJson.Dumps(row) + "\n"));

    private static JsonNode Setting(JsonObject settings, params string[] path)
    {
        JsonNode? node = settings;
        foreach (var key in path)
        {
            node = (node as JsonObject)?[key];
        }

        return node ?? throw new ScriptException($"src/agent/eval.yaml has no {string.Join('.', path)}.");
    }

    // Python's bool(value) for JSON values.
    private static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonObject mapping => mapping.Count > 0,
        JsonArray list => list.Count > 0,
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => value.GetValue<double>() != 0,
            _ => false,
        },
        _ => false,
    };
}
