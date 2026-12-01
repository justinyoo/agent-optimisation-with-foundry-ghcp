// The locked scorecard for the file-based apps in src/scripts: `#:include _lib/LockedScorecard.cs` next to
// _common/ConsoleOutput.cs, with the ContosoTravel.Shared `#:project` directive (for TextHash).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>One dimension of the locked scorecard.</summary>
/// <param name="Id">A stable snake_case identifier.</param>
/// <param name="Weight">Relative importance, 1 to 10.</param>
/// <param name="Description">The observable criterion the judge scores from 1 to 5.</param>
/// <param name="AlwaysApplicable">True when the judge scores it for every answer instead of first checking whether it applies.</param>
/// <param name="Policy">True for the policy dimensions that a version must not lose to count as better.</param>
public sealed record LockedDimension(string Id, int Weight, string Description, bool AlwaysApplicable, bool Policy);

/// <summary>The reviewed scorecard in <c>data/scorecard.json</c>.</summary>
public sealed record LockedScorecardDefinition(
    string Name, string DisplayName, string Description, double PassThreshold, IReadOnlyList<LockedDimension> Dimensions)
{
    /// <summary>The ids of the policy dimensions, in file order.</summary>
    public IReadOnlyList<string> PolicyDimensions => [.. Dimensions.Where(dimension => dimension.Policy).Select(dimension => dimension.Id)];
}

/// <summary>
/// Reads and checks <c>data/scorecard.json</c>, the scorecard every version is scored with, builds the request that
/// registers it as a rubric evaluator, and compares it with the draft Rubric Evaluator writes from v1's traces.
/// </summary>
public static partial class LockedScorecard
{
    /// <summary>The locked scorecard, relative to the repository root.</summary>
    public const string RelativePath = "data/scorecard.json";

    /// <summary>The tag that records which file content an evaluator version was registered from.</summary>
    public const string ShaTag = "sha256";

    /// <summary>The locked scorecard in the repository at <paramref name="root"/>.</summary>
    public static string PathIn(string root) => Path.Combine(root, "data", "scorecard.json");

    /// <summary>Reads and checks the locked scorecard of the repository at <paramref name="root"/>.</summary>
    /// <exception cref="ScriptException">The file is missing, not JSON, or breaks a rule.</exception>
    public static LockedScorecardDefinition Load(string root)
    {
        var path = PathIn(root);
        if (!File.Exists(path))
        {
            throw new ScriptException($"{RelativePath} is missing.");
        }

        try
        {
            return Parse(JsonNode.Parse(File.ReadAllText(path)));
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"{RelativePath} is not valid JSON: {ex.Message}");
        }
    }

    /// <summary>The SHA-256 the registered evaluator is tagged with: of the file, CRLF hashed as LF.</summary>
    public static string Sha256(string root) => TextHash.Sha256File(PathIn(root));

    /// <summary>Checks a scorecard document: the rules the service applies to rubrics, plus at least one policy dimension.</summary>
    /// <exception cref="ScriptException">The first rule the document breaks.</exception>
    public static LockedScorecardDefinition Parse(JsonNode? node)
    {
        var json = node as JsonObject ?? throw new ScriptException($"{RelativePath} must hold a JSON object.");
        var threshold = json["pass_threshold"] is JsonValue value && value.TryGetValue(out double number) ? number : double.NaN;
        if (!(threshold > 0 && threshold <= 1))
        {
            throw new ScriptException($"{RelativePath}: pass_threshold must be a number above 0 and at most 1.");
        }

        if (json["dimensions"] is not JsonArray { Count: > 0 and <= 20 } items)
        {
            throw new ScriptException($"{RelativePath}: dimensions must list 1 to 20 dimensions.");
        }

        var dimensions = new List<LockedDimension>();
        foreach (var item in items)
        {
            var dimension = item as JsonObject ?? throw new ScriptException($"{RelativePath}: every dimension must be a JSON object.");
            var id = Text(dimension, "id");
            if (!SnakeCase().IsMatch(id))
            {
                throw new ScriptException($"{RelativePath}: dimension id '{id}' must be snake_case.");
            }

            if (dimensions.Any(existing => existing.Id == id))
            {
                throw new ScriptException($"{RelativePath}: dimension id '{id}' appears twice.");
            }

            if (dimension["weight"] is not JsonValue weightValue || !weightValue.TryGetValue(out int weight) || weight is < 1 or > 10)
            {
                throw new ScriptException($"{RelativePath}: dimension {id} needs a whole-number weight from 1 to 10.");
            }

            dimensions.Add(new LockedDimension(id, weight, Text(dimension, "description"), Flag(dimension, "always_applicable"), Flag(dimension, "policy")));
        }

        if (!dimensions.Any(dimension => dimension.Policy))
        {
            throw new ScriptException($"{RelativePath}: mark at least one dimension \"policy\": true; compare uses them to check that a version kept the policy decisions right.");
        }

        return new LockedScorecardDefinition(Text(json, "name"), Text(json, "display_name"), Text(json, "description"), threshold, dimensions);
    }

    /// <summary>
    /// The body that registers the scorecard as a quality rubric evaluator, tagged with the file's SHA-256. The
    /// <c>policy</c> marks stay local: the service has no such field.
    /// </summary>
    public static JsonObject CreateBody(LockedScorecardDefinition scorecard, string sha256)
    {
        ArgumentNullException.ThrowIfNull(scorecard);
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        var dimensions = new JsonArray();
        foreach (var dimension in scorecard.Dimensions)
        {
            var item = new JsonObject { ["id"] = dimension.Id, ["description"] = dimension.Description, ["weight"] = dimension.Weight };
            if (dimension.AlwaysApplicable)
            {
                item["always_applicable"] = true;
            }

            dimensions.Add((JsonNode)item);
        }

        return new JsonObject
        {
            ["name"] = scorecard.Name,
            ["display_name"] = scorecard.DisplayName,
            ["description"] = scorecard.Description,
            ["categories"] = new JsonArray("quality", "agents"),
            ["tags"] = new JsonObject { [ShaTag] = sha256 },
            ["definition"] = new JsonObject
            {
                ["type"] = "rubric",
                ["dimensions"] = dimensions,
                ["pass_threshold"] = scorecard.PassThreshold,
            },
        };
    }

    /// <summary>
    /// What a person reviewing the draft should notice: the draft's dimensions with their weights, and which of them
    /// the locked scorecard covers by the same id.
    /// </summary>
    /// <param name="draft">The draft evaluator version as the service returned it.</param>
    /// <param name="scorecard">The locked scorecard.</param>
    public static IReadOnlyList<string> Compare(JsonObject draft, LockedScorecardDefinition scorecard)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(scorecard);
        var drafted = ((draft["definition"] as JsonObject)?["dimensions"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(dimension => (
                Id: dimension["id"] is JsonValue id && id.GetValueKind() == JsonValueKind.String ? id.GetValue<string>() : "?",
                Weight: dimension["weight"]?.ToJsonString() ?? "-"))
            .ToList();
        var locked = scorecard.Dimensions.Select(dimension => dimension.Id).ToHashSet(StringComparer.Ordinal);
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"Draft: {drafted.Count} dimensions. Locked scorecard: {scorecard.Dimensions.Count} dimensions, pass threshold {scorecard.PassThreshold:0.##}."),
        };
        lines.AddRange(drafted.Select(dimension =>
            $"  draft  {dimension.Id} (weight {dimension.Weight}){(locked.Contains(dimension.Id) ? ", also locked" : "")}"));
        lines.AddRange(scorecard.Dimensions.Select(dimension =>
            $"  locked {dimension.Id} (weight {dimension.Weight}){(dimension.Policy ? ", policy" : "")}"));
        return lines;
    }

    private static string Text(JsonObject json, string key) =>
        json[key] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() is { Length: > 0 } text
            ? text
            : throw new ScriptException($"{RelativePath}: {key} must be non-empty text.");

    private static bool Flag(JsonObject json, string key) => json[key] switch
    {
        null => false,
        JsonValue value when value.GetValueKind() is JsonValueKind.True or JsonValueKind.False => value.GetValue<bool>(),
        _ => throw new ScriptException($"{RelativePath}: {key} must be true or false."),
    };

    [GeneratedRegex("^[a-z][a-z0-9]*(_[a-z0-9]+)*$")]
    private static partial Regex SnakeCase();
}
