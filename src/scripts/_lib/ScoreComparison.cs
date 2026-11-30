// Score comparison for src/scripts/compare-scores.cs: `#:include _lib/ScoreComparison.cs` next to _lib/PyStatistics.cs,
// _lib/VersionLabels.cs, and _common/ConsoleOutput.cs, with the ContosoTravel.Agent.Tools `#:project` directive.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Scripts;

/// <summary>One version's results, summarized from the output items of its scoring runs.</summary>
/// <param name="Label">The version label, such as <c>v1</c>.</param>
/// <param name="Version">The agent version of the label's last run.</param>
/// <param name="Scored">Rows that got a score.</param>
/// <param name="Errors">Rows without a score.</param>
/// <param name="Mean">The mean score, or null when no row was scored.</param>
/// <param name="PassRate">The share of scored rows that passed.</param>
/// <param name="Levels">The mean score per question level.</param>
/// <param name="Weakest">The dimension with the lowest mean (the first one on a tie), with that mean.</param>
/// <param name="Dimensions">The mean of every applicable scorecard dimension.</param>
/// <param name="P50">The median answer time in seconds.</param>
/// <param name="P95">The 95th-percentile answer time in seconds.</param>
/// <param name="Tokens">The mean agent tokens per answer.</param>
public sealed record ScoreSummary(
    string Label,
    string Version,
    int Scored,
    int Errors,
    double? Mean,
    double? PassRate,
    IReadOnlyDictionary<string, double> Levels,
    (string Id, double Mean)? Weakest,
    IReadOnlyDictionary<string, double> Dimensions,
    double? P50,
    double? P95,
    double? Tokens);

/// <summary>
/// The pure parts of <c>compare-scores.cs</c>, a port of <c>src/scripts/compare_scores.py</c>: grouping the recorded
/// runs by label, summarizing each label's output items, and the two Markdown tables, with Python's numbers.
/// </summary>
public static class ScoreComparison
{
    private static readonly string[] LevelNames = ["easy", "medium", "hard"];

    /// <summary>The runs of <c>runs.jsonl</c> by label: labels in session order (<see cref="VersionLabels.All"/>), unknown labels last in order of appearance.</summary>
    public static IReadOnlyList<(string Label, IReadOnlyList<JsonObject> Runs)> GroupRuns(IEnumerable<JsonObject> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        var groups = new List<(string Label, List<JsonObject> Runs)>();
        foreach (var run in runs)
        {
            var label = Str(run["label"]);
            var index = groups.FindIndex(group => group.Label == label);
            if (index < 0)
            {
                groups.Add((label, [run]));
            }
            else
            {
                groups[index].Runs.Add(run);
            }
        }

        return [.. groups
            .OrderBy(group => Rank(group.Label))
            .Select(group => (group.Label, (IReadOnlyList<JsonObject>)group.Runs))];
    }

    /// <summary>The version a label shows: the <c>version</c> of its last run.</summary>
    public static string Version(IReadOnlyList<JsonObject> runs)
    {
        ArgumentNullException.ThrowIfNull(runs);
        return Str(runs[^1]["version"]);
    }

    /// <summary>Python's <c>summarize</c>: scores, pass rate, levels, dimensions, latency, and tokens of a label's output items.</summary>
    /// <param name="label">The version label.</param>
    /// <param name="version">The agent version shown for the label.</param>
    /// <param name="items">Every output item of the label's runs.</param>
    /// <param name="levels">The level of each testing question by name, for items whose row has no <c>level</c>.</param>
    public static ScoreSummary Summarize(string label, string version, IEnumerable<JsonObject> items, IReadOnlyDictionary<string, string> levels)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(levels);
        var scores = new List<double>();
        var latencies = new List<double>();
        var tokens = new List<double>();
        var passed = 0;
        var errors = 0;
        var byLevel = new List<(string Key, List<double> Values)>();
        var dimensions = new List<(string Key, List<double> Values)>();
        foreach (var item in items)
        {
            var result = (item["results"] as JsonArray)?.FirstOrDefault() as JsonObject;
            if (result is null || result.Count == 0 || Number(result["score"]) is not { } score)
            {
                errors++;
                continue;
            }

            scores.Add(score);
            passed += IsTruthy(result["passed"]) ? 1 : 0;
            var source = item["datasource_item"] as JsonObject;
            var level = IsTruthy(source?["level"]) ? Str(source!["level"]) : levels.GetValueOrDefault(Text(source?["name"]) ?? "", "unknown");
            Add(byLevel, level, score);
            foreach (var dimension in ((result["properties"] as JsonObject)?["dimension_scores"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (IsTruthy(dimension["applicable"]) && Number(dimension["score"]) is { } dimensionScore)
                {
                    Add(dimensions, Str(dimension["id"]), dimensionScore);
                }
            }

            var sample = item["sample"] as JsonObject;
            if (IsTruthy(sample?["latency_ms"]) && Number(sample!["latency_ms"]) is { } latency)
            {
                latencies.Add(latency / 1000);
            }

            var usage = sample?["usage"] as JsonObject;
            if (IsTruthy(usage?["total_tokens"]) && Number(usage!["total_tokens"]) is { } total)
            {
                tokens.Add(total);
            }
        }

        // min() keeps the first of equal means, in the order the dimensions first appeared.
        (string Id, double Mean)? weakest = null;
        foreach (var (id, values) in dimensions)
        {
            var mean = PyStatistics.Mean(values);
            if (weakest is null || mean < weakest.Value.Mean)
            {
                weakest = (id, mean);
            }
        }

        return new ScoreSummary(
            label,
            version,
            scores.Count,
            errors,
            scores.Count > 0 ? PyStatistics.Mean(scores) : null,
            scores.Count > 0 ? (double)passed / scores.Count : null,
            byLevel.ToDictionary(pair => pair.Key, pair => PyStatistics.Mean(pair.Values)),
            weakest,
            dimensions.ToDictionary(pair => pair.Key, pair => PyStatistics.Mean(pair.Values)),
            PyStatistics.Percentile(latencies, 0.5),
            PyStatistics.Percentile(latencies, 0.95),
            tokens.Count > 0 ? PyStatistics.Mean(tokens) : null);
    }

    /// <summary>The comparison table: one row per label with mean score, change vs v1, pass rate, levels, weakest area, speed, and tokens.</summary>
    public static string Table(IReadOnlyList<ScoreSummary> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var baseline = rows.FirstOrDefault(row => row.Label == "v1")?.Mean;
        string[] headers = ["Version", "Agent", "Rows scored", "Mean score", "Change vs v1", "Pass rate", "Easy", "Medium", "Hard", "Weakest area", "P50 s", "P95 s", "Avg agent tokens"];
        ColumnAlign[] alignments = [ColumnAlign.Left, .. Enumerable.Repeat(ColumnAlign.Right, 8), ColumnAlign.Left, ColumnAlign.Right, ColumnAlign.Right, ColumnAlign.Right];
        return MarkdownTable.Render(headers, rows.Select(row =>
        {
            double? change = baseline is not null && row.Mean is not null ? row.Mean - baseline : null;
            return (IReadOnlyList<string?>)
            [
                row.Label,
                row.Version,
                row.Scored.ToString(CultureInfo.InvariantCulture),
                Format(row.Mean),
                change is { } delta ? (double.IsNegative(delta) ? "" : "+") + PyStatistics.Fixed(delta, 2) : "—",
                row.PassRate is { } rate ? PyStatistics.Fixed(rate * 100, 0) + "%" : "—",
                .. LevelNames.Select(level => Format(row.Levels.TryGetValue(level, out var mean) ? mean : null)),
                row.Weakest is { } weakest ? $"{weakest.Id} ({PyStatistics.Fixed(weakest.Mean, 1)})" : "—",
                Format(row.P50, 1),
                Format(row.P95, 1),
                row.Tokens is { } average ? Math.Round(average, MidpointRounding.ToEven).ToString("F0", CultureInfo.InvariantCulture) : "—",
            ];
        }), alignments);
    }

    /// <summary>The dimension table: the mean (1-5) of every scorecard dimension per label, dimensions in name order.</summary>
    public static string DimensionTable(IReadOnlyList<ScoreSummary> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var names = rows.SelectMany(row => row.Dimensions.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return MarkdownTable.Render(
            ["Dimension (1-5)", .. rows.Select(row => row.Label)],
            names.Select(name => (IReadOnlyList<string?>)[$"`{name}`", .. rows.Select(row => Format(row.Dimensions.TryGetValue(name, out var mean) ? mean : null))]),
            [ColumnAlign.Left, .. rows.Select(_ => ColumnAlign.Right)]);
    }

    private static string Format(double? value, int digits = 2) => value is { } number ? PyStatistics.Fixed(number, digits) : "—";

    // LABEL_ORDER.index(label), or 99 for a label the session does not know.
    private static int Rank(string label)
    {
        for (var i = 0; i < VersionLabels.All.Count; i++)
        {
            if (VersionLabels.All[i] == label)
            {
                return i;
            }
        }

        return 99;
    }

    private static void Add(List<(string Key, List<double> Values)> groups, string key, double value)
    {
        var index = groups.FindIndex(group => group.Key == key);
        if (index < 0)
        {
            groups.Add((key, [value]));
        }
        else
        {
            groups[index].Values.Add(value);
        }
    }

    // Python's float(value) for the numbers and numeric strings the service sends.
    private static double? Number(JsonNode? node) => node switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
        JsonValue value when value.GetValueKind() == JsonValueKind.String
            && double.TryParse(value.GetValue<string>().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    // Python's str() of a JSON value: None for null, a string as is, and JSON text otherwise.
    private static string Str(JsonNode? node) => node switch
    {
        null => "None",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        _ => PythonJson.Dumps(node),
    };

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
}
