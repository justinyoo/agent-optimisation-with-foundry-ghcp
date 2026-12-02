// The hill-climbing view of step 07 compare, for src/scripts/compare-scores.cs: `#:include _lib/Climb.cs` next to
// _lib/PyStatistics.cs and _common/ConsoleOutput.cs, with the ContosoTravel.Agent.Tools `#:project` directive.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>The token prices in <c>data/model-prices.json</c>, by deployment name, per <see cref="PerTokens"/> tokens.</summary>
public sealed record ModelPrices(string Currency, double PerTokens, IReadOnlyDictionary<string, (double Input, double CachedInput, double Output)> Deployments)
{
    /// <summary>No prices: every cost reads as unknown.</summary>
    public static ModelPrices None { get; } = new("USD", 1_000_000, new Dictionary<string, (double, double, double)>());

    /// <summary>Reads <c>data/model-prices.json</c> of the repository at <paramref name="root"/>; <see cref="None"/> when it is missing.</summary>
    /// <exception cref="ScriptException">The file is not valid.</exception>
    public static ModelPrices Load(string root)
    {
        var path = Path.Combine(root, "data", "model-prices.json");
        if (!File.Exists(path))
        {
            return None;
        }

        try
        {
            var json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new ScriptException("data/model-prices.json must hold a JSON object.");
            var deployments = new Dictionary<string, (double, double, double)>(StringComparer.Ordinal);
            foreach (var (name, node) in json["deployments"] as JsonObject ?? [])
            {
                var price = node as JsonObject ?? throw new ScriptException($"data/model-prices.json: {name} must be an object.");
                deployments[name] = (Number(price, "input"), Number(price, "cached_input"), Number(price, "output"));
            }

            return new ModelPrices(
                json["currency"]?.GetValue<string>() ?? "USD",
                json["per_tokens"] is JsonValue per && per.TryGetValue(out double tokens) && tokens > 0 ? tokens : 1_000_000,
                deployments);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new ScriptException($"data/model-prices.json is not valid: {ex.Message}");
        }

        static double Number(JsonObject price, string key) =>
            price[key] is JsonValue value && value.TryGetValue(out double number) && number >= 0
                ? number
                : throw new ScriptException($"data/model-prices.json: every deployment needs a non-negative {key} price.");
    }

    /// <summary>
    /// The cost of one answer from its eval sample: uncached prompt tokens, cached prompt tokens, and completion tokens at
    /// the price of the deployment that answered. Null when the deployment has no price or the sample has no usage.
    /// </summary>
    public double? CostOf(JsonObject? sample)
    {
        if (sample?["model"] is not JsonValue model || model.GetValueKind() != JsonValueKind.String
            || !Deployments.TryGetValue(model.GetValue<string>(), out var price)
            || sample["usage"] is not JsonObject usage
            || Count(usage["prompt_tokens"]) is not { } prompt
            || Count(usage["completion_tokens"]) is not { } completion)
        {
            return null;
        }

        var cached = Math.Min(Count(usage["cached_tokens"]) ?? 0, prompt);
        return ((prompt - cached) * price.Input + cached * price.CachedInput + completion * price.Output) / PerTokens;

        static double? Count(JsonNode? node) => node is JsonValue value && value.TryGetValue(out double number) ? number : null;
    }
}

/// <summary>One scored version as an attempt on the hill: its mean score per testing question, per dimension, and its cost.</summary>
/// <param name="Label">The version label.</param>
/// <param name="Version">The agent version.</param>
/// <param name="Questions">The mean score of each testing question over the label's rounds.</param>
/// <param name="Dimensions">For each scorecard dimension, the mean 1-5 score of each question it applied to.</param>
/// <param name="CostPerAnswer">The mean cost of an answer, or null when the answering deployment has no price.</param>
/// <param name="AnswerMean">The mean of every scored answer, the version table's mean score; null to use the question means.</param>
public sealed record Attempt(
    string Label,
    string Version,
    IReadOnlyDictionary<string, double> Questions,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Dimensions,
    double? CostPerAnswer,
    double? AnswerMean = null)
{
    /// <summary>
    /// The mean score shown for the attempt: the mean of every scored answer, like the version table, or the mean of the
    /// question means when that isn't known. The two differ only when some rounds of a question errored.
    /// </summary>
    public double? Mean => AnswerMean ?? (Questions.Count > 0 ? Questions.Values.Average() : null);

    /// <summary>Builds an attempt from every output item of a label's scoring rounds; items without a score are skipped.</summary>
    public static Attempt From(string label, string version, IEnumerable<JsonObject> items, ModelPrices prices)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(prices);
        var questions = new Dictionary<string, List<double>>(StringComparer.Ordinal);
        var dimensions = new Dictionary<string, Dictionary<string, List<double>>>(StringComparer.Ordinal);
        var costs = new List<double>();
        var answers = new List<double>();
        foreach (var item in items)
        {
            var result = (item["results"] as JsonArray)?.FirstOrDefault() as JsonObject;
            var name = (item["datasource_item"] as JsonObject)?["name"] is JsonValue value && value.GetValueKind() == JsonValueKind.String
                ? value.GetValue<string>()
                : null;
            if (name is null || Score(result?["score"]) is not { } score)
            {
                continue;
            }

            Add(questions, name, score);
            answers.Add(score);
            foreach (var dimension in ((result!["properties"] as JsonObject)?["dimension_scores"] as JsonArray ?? []).OfType<JsonObject>())
            {
                if (dimension["applicable"] is JsonValue applicable && applicable.GetValueKind() == JsonValueKind.True
                    && dimension["id"] is JsonValue id && id.GetValueKind() == JsonValueKind.String
                    && Score(dimension["score"]) is { } dimensionScore)
                {
                    if (!dimensions.TryGetValue(id.GetValue<string>(), out var perQuestion))
                    {
                        dimensions[id.GetValue<string>()] = perQuestion = new Dictionary<string, List<double>>(StringComparer.Ordinal);
                    }

                    Add(perQuestion, name, dimensionScore);
                }
            }

            if (prices.CostOf(item["sample"] as JsonObject) is { } cost)
            {
                costs.Add(cost);
            }
        }

        return new Attempt(
            label,
            version,
            questions.ToDictionary(pair => pair.Key, pair => pair.Value.Average(), StringComparer.Ordinal),
            dimensions.ToDictionary(
                pair => pair.Key,
                pair => (IReadOnlyDictionary<string, double>)pair.Value.ToDictionary(question => question.Key, question => question.Value.Average(), StringComparer.Ordinal),
                StringComparer.Ordinal),
            costs.Count > 0 ? costs.Average() : null,
            answers.Count > 0 ? answers.Average() : null);

        static void Add(Dictionary<string, List<double>> lists, string key, double value)
        {
            if (!lists.TryGetValue(key, out var list))
            {
                lists[key] = list = [];
            }

            list.Add(value);
        }
    }

    private static double? Score(JsonNode? node) => node switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.Number => value.GetValue<double>(),
        JsonValue value when value.GetValueKind() == JsonValueKind.String
            && double.TryParse(value.GetValue<string>().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };
}

/// <summary>A paired difference between two attempts over the questions both scored, with its 95% bootstrap interval.</summary>
public sealed record PairedDifference(int Questions, double Delta, double Low, double High);

/// <summary>One step of the climb: an attempt judged against the best version so far.</summary>
/// <param name="Label">The attempt.</param>
/// <param name="Version">Its agent version.</param>
/// <param name="Mean">Its mean score.</param>
/// <param name="ComparedWith">The best version so far when it was judged; null for the start.</param>
/// <param name="Difference">The paired difference from that version; null for the start.</param>
/// <param name="Verdict"><c>start</c>, <c>up</c>, <c>flat</c>, or <c>down</c>: up or down only when the interval excludes zero.</param>
/// <param name="PolicyChecked">How many policy dimensions both versions were scored on.</param>
/// <param name="PolicyDrops">The policy dimensions that went down, beyond doubt, from the best version so far.</param>
/// <param name="CostPerAnswer">The attempt's mean cost per answer, when known.</param>
/// <param name="CostChange">Its cost relative to the best version so far (0.2 is 20% more), when both are known.</param>
/// <param name="Decision"><c>start</c>, <c>new best</c>, or why the best version stays.</param>
/// <param name="Best">The best version after this step.</param>
public sealed record ClimbStep(
    string Label,
    string Version,
    double? Mean,
    string? ComparedWith,
    PairedDifference? Difference,
    string Verdict,
    int PolicyChecked,
    IReadOnlyList<string> PolicyDrops,
    double? CostPerAnswer,
    double? CostChange,
    string Decision,
    string Best);

/// <summary>
/// Walks the scored versions in order and keeps the best one, the hill-climbing rule of the session: an attempt becomes
/// the new best only when it beats the current best by more than the noise (the 95% interval of the paired difference
/// over the testing questions is above zero) and no policy dimension went down. Everything is deterministic: the same
/// scores always give the same intervals.
/// </summary>
public static class Climb
{
    /// <summary>Bootstrap resamples per interval.</summary>
    public const int Resamples = 4000;

    /// <summary>The fixed seed of the bootstrap, so the same scores always give the same intervals.</summary>
    public const ulong Seed = 331;

    /// <summary>A cost at least this much lower than the best version's makes a flat attempt a cheaper option.</summary>
    public const double CheaperBy = 0.1;

    /// <summary>The paired difference <c>after - before</c> over the questions both scored, with a 95% percentile bootstrap interval.</summary>
    public static PairedDifference Paired(IReadOnlyDictionary<string, double> before, IReadOnlyDictionary<string, double> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var differences = before.Keys
            .Where(after.ContainsKey)
            .Order(StringComparer.Ordinal)
            .Select(question => after[question] - before[question])
            .ToArray();
        if (differences.Length == 0)
        {
            return new PairedDifference(0, 0, 0, 0);
        }

        var delta = differences.Average();
        if (differences.Length == 1)
        {
            return new PairedDifference(1, delta, delta, delta);
        }

        var state = Seed;
        var means = new double[Resamples];
        for (var resample = 0; resample < Resamples; resample++)
        {
            var sum = 0.0;
            for (var i = 0; i < differences.Length; i++)
            {
                sum += differences[(int)(Next(ref state) % (ulong)differences.Length)];
            }

            means[resample] = sum / differences.Length;
        }

        Array.Sort(means);
        return new PairedDifference(differences.Length, delta, means[(int)(Resamples * 0.025)], means[(int)(Resamples * 0.975) - 1]);
    }

    /// <summary>Judges every attempt against the best version so far, starting from v1 (or the first attempt).</summary>
    /// <param name="attempts">The attempts in session order.</param>
    /// <param name="policyDimensions">The scorecard dimensions an attempt must not lose.</param>
    public static IReadOnlyList<ClimbStep> Walk(IReadOnlyList<Attempt> attempts, IReadOnlyList<string> policyDimensions)
    {
        ArgumentNullException.ThrowIfNull(attempts);
        ArgumentNullException.ThrowIfNull(policyDimensions);
        var ordered = attempts.Where(attempt => attempt.Label == "v1").Concat(attempts.Where(attempt => attempt.Label != "v1")).ToList();
        var steps = new List<ClimbStep>();
        Attempt? best = null;
        foreach (var attempt in ordered)
        {
            if (best is null)
            {
                best = attempt;
                steps.Add(new ClimbStep(attempt.Label, attempt.Version, attempt.Mean, null, null, "start", 0, [], attempt.CostPerAnswer, null, "start", attempt.Label));
                continue;
            }

            var difference = Paired(best.Questions, attempt.Questions);
            var verdict = difference.Questions == 0 ? "no overlap" : difference.Low > 0 ? "up" : difference.High < 0 ? "down" : "flat";
            var compared = policyDimensions
                .Where(dimension => best.Dimensions.ContainsKey(dimension) && attempt.Dimensions.ContainsKey(dimension))
                .Select(dimension => (Dimension: dimension, Difference: Paired(best.Dimensions[dimension], attempt.Dimensions[dimension])))
                .Where(pair => pair.Difference.Questions > 0)
                .ToList();
            var drops = compared.Where(pair => pair.Difference.High < 0).Select(pair => pair.Dimension).ToList();
            double? costChange = attempt.CostPerAnswer is { } cost && best.CostPerAnswer is { } bestCost && bestCost > 0 ? cost / bestCost - 1 : null;
            string decision;
            if (drops.Count > 0)
            {
                decision = "stay: policy went down";
            }
            else if (verdict == "up")
            {
                decision = "new best";
                best = attempt;
            }
            else if (verdict == "flat" && costChange <= -CheaperBy)
            {
                decision = $"stay; {Percent(-costChange!.Value)} cheaper option";
            }
            else
            {
                decision = "stay";
            }

            steps.Add(new ClimbStep(attempt.Label, attempt.Version, attempt.Mean, steps[^1].Best, difference, verdict, compared.Count, drops, attempt.CostPerAnswer, costChange, decision, best.Label));
        }

        return steps;
    }

    /// <summary>The climb table: each attempt, its difference from the best version so far, and the decision.</summary>
    public static string Table(IReadOnlyList<ClimbStep> steps, string currency = "USD")
    {
        ArgumentNullException.ThrowIfNull(steps);
        string[] headers = ["Attempt", "Agent", "Mean score", "Vs best so far", "95% interval", "Verdict", "Policy", "Cost / answer", "Decision", "Best so far"];
        ColumnAlign[] alignments =
        [
            ColumnAlign.Left, ColumnAlign.Right, ColumnAlign.Right, ColumnAlign.Right, ColumnAlign.Right,
            ColumnAlign.Left, ColumnAlign.Left, ColumnAlign.Right, ColumnAlign.Left, ColumnAlign.Left,
        ];
        return MarkdownTable.Render(headers, steps.Select(step => (IReadOnlyList<string?>)
        [
            step.Label,
            step.Version,
            Fixed(step.Mean),
            step.Difference is { } difference ? $"{Signed(difference.Delta)} vs {step.ComparedWith}" : "—",
            step.Difference is { Questions: > 1 } interval ? $"[{Signed(interval.Low)}, {Signed(interval.High)}]" : "—",
            step.Verdict,
            step.Verdict == "start" ? "—" : step.PolicyChecked == 0 ? "not scored" : step.PolicyDrops.Count == 0 ? "held" : "down: " + string.Join(", ", step.PolicyDrops),
            step.CostPerAnswer is { } cost
                ? Money(cost, currency) + (step.CostChange is { } change ? $" ({(change < 0 ? "-" : "+")}{Percent(Math.Abs(change))})" : "")
                : "—",
            step.Decision == "new best" ? "**new best**" : step.Decision,
            step.Best,
        ]), alignments);
    }

    /// <summary>One sentence on where the climb ended: the best version, its gain over the start, and how many steps went up.</summary>
    public static string Summary(IReadOnlyList<ClimbStep> steps, IReadOnlyList<Attempt> attempts)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(attempts);
        if (steps.Count == 0)
        {
            return "No scored versions yet.";
        }

        var start = steps[0].Label;
        var best = steps[^1].Best;
        var ups = steps.Count(step => step.Decision == "new best");
        if (best == start)
        {
            return $"Best so far: {start}, the starting point. {steps.Count - 1} attempt(s) scored, none beat it beyond the noise yet.";
        }

        var gain = Paired(attempts.Single(attempt => attempt.Label == start).Questions, attempts.Single(attempt => attempt.Label == best).Questions);
        return $"Best so far: {best}, {Signed(gain.Delta)} over {start} (95% interval [{Signed(gain.Low)}, {Signed(gain.High)}]). "
            + $"{ups} of {steps.Count - 1} attempt(s) went up beyond the noise.";
    }

    /// <summary>A Mermaid chart: a bar per attempt and a line for the best score so far.</summary>
    public static string Mermaid(IReadOnlyList<ClimbStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var bests = BestScores(steps);
        var (low, high) = Range(steps, bests);
        var builder = new StringBuilder();
        builder.Append("```mermaid\nxychart-beta\n    title \"The climb: each attempt (bars) and the best so far (line)\"\n");
        builder.Append("    x-axis [").AppendJoin(", ", steps.Select(step => $"\"{step.Label}\"")).Append("]\n");
        builder.Append(CultureInfo.InvariantCulture, $"    y-axis \"Mean score\" {low:0.0} --> {high:0.0}\n");
        builder.Append("    bar [").AppendJoin(", ", steps.Select(step => Fixed(step.Mean ?? 0))).Append("]\n");
        builder.Append("    line [").AppendJoin(", ", bests.Select(score => Fixed(score))).Append("]\n```");
        return builder.ToString();
    }

    /// <summary>
    /// A standalone SVG of the climb: a bar per attempt (green when it became the new best), its score and verdict, and
    /// a staircase for the best score so far.
    /// </summary>
    public static string Svg(IReadOnlyList<ClimbStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var bests = BestScores(steps);
        var (low, high) = Range(steps, bests);
        const double left = 64, top = 56, plotHeight = 240, minimumWidth = 760;
        var count = Math.Max(steps.Count, 1);
        var width = Math.Max(minimumWidth, left + 24 + 96 * count);
        var slot = (width - left - 24) / count;
        var barWidth = Math.Min(slot * 0.6, 72);
        var height = top + plotHeight + 64;
        double Y(double score) => top + plotHeight * (1 - (score - low) / (high - low));
        string N(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

        var svg = new StringBuilder();
        svg.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"0 0 {N(width)} {N(height)}\" font-family=\"Segoe UI, Helvetica, Arial, sans-serif\">\n");
        svg.Append(CultureInfo.InvariantCulture, $"  <rect width=\"{N(width)}\" height=\"{N(height)}\" fill=\"#ffffff\"/>\n");
        svg.Append("  <text x=\"16\" y=\"28\" font-size=\"16\" font-weight=\"600\" fill=\"#111827\">The climb: mean score of each attempt on the locked scorecard</text>\n");
        svg.Append("  <text x=\"16\" y=\"46\" font-size=\"12\" fill=\"#4b5563\">Green bars beat the best version so far beyond the noise; the blue staircase is the best score so far.</text>\n");
        for (var tick = Math.Round(low, 1); tick <= high + 1e-9; tick += 0.1)
        {
            var y = Y(tick);
            svg.Append(CultureInfo.InvariantCulture, $"  <line x1=\"{N(left)}\" y1=\"{N(y)}\" x2=\"{N(width - 24)}\" y2=\"{N(y)}\" stroke=\"#e5e7eb\"/>\n");
            svg.Append(CultureInfo.InvariantCulture, $"  <text x=\"{N(left - 8)}\" y=\"{N(y + 4)}\" font-size=\"11\" text-anchor=\"end\" fill=\"#6b7280\">{tick:0.0}</text>\n");
        }

        var staircase = new StringBuilder();
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var x = left + slot * i;
            var score = step.Mean ?? low;
            var color = step.Decision switch
            {
                "start" => "#6b7280",
                "new best" => "#16a34a",
                _ when step.PolicyDrops.Count > 0 => "#f59e0b",
                _ => "#cbd5e1",
            };
            svg.Append(CultureInfo.InvariantCulture, $"  <rect x=\"{N(x + (slot - barWidth) / 2)}\" y=\"{N(Y(score))}\" width=\"{N(barWidth)}\" height=\"{N(top + plotHeight - Y(score))}\" fill=\"{color}\"/>\n");
            svg.Append(CultureInfo.InvariantCulture, $"  <text x=\"{N(x + slot / 2)}\" y=\"{N(Y(score) - 6)}\" font-size=\"12\" text-anchor=\"middle\" fill=\"#111827\">{Fixed(step.Mean)}</text>\n");
            svg.Append(CultureInfo.InvariantCulture, $"  <text x=\"{N(x + slot / 2)}\" y=\"{N(top + plotHeight + 18)}\" font-size=\"12\" text-anchor=\"middle\" fill=\"#111827\">{Escape(step.Label)}</text>\n");
            svg.Append(CultureInfo.InvariantCulture, $"  <text x=\"{N(x + slot / 2)}\" y=\"{N(top + plotHeight + 34)}\" font-size=\"11\" text-anchor=\"middle\" fill=\"#4b5563\">{Escape(step.Verdict)}</text>\n");
            var best = Y(bests[i]);
            staircase.Append(CultureInfo.InvariantCulture, $"{(i == 0 ? "M" : " L")}{N(x)},{N(best)} L{N(x + slot)},{N(best)}");
        }

        svg.Append(CultureInfo.InvariantCulture, $"  <path d=\"{staircase}\" fill=\"none\" stroke=\"#1d4ed8\" stroke-width=\"3\"/>\n");
        svg.Append(CultureInfo.InvariantCulture, $"  <line x1=\"{N(left)}\" y1=\"{N(top + plotHeight)}\" x2=\"{N(width - 24)}\" y2=\"{N(top + plotHeight)}\" stroke=\"#9ca3af\"/>\n");
        svg.Append("</svg>\n");
        return svg.ToString();
    }

    // The best score so far after each step.
    private static double[] BestScores(IReadOnlyList<ClimbStep> steps)
    {
        var means = steps.ToDictionary(step => step.Label, step => step.Mean ?? 0, StringComparer.Ordinal);
        return [.. steps.Select(step => means[step.Best])];
    }

    // A y range in tenths around every bar and the staircase.
    private static (double Low, double High) Range(IReadOnlyList<ClimbStep> steps, double[] bests)
    {
        var values = steps.Select(step => step.Mean ?? 0).Concat(bests).ToList();
        if (values.Count == 0)
        {
            return (0, 1);
        }

        var low = Math.Max(0, Math.Floor(values.Min() * 10 - 1) / 10);
        var high = Math.Min(1, Math.Ceiling(values.Max() * 10 + 0.5) / 10);
        return high - low < 0.2 ? (Math.Max(0, low - 0.1), Math.Min(1, high + 0.1)) : (low, high);
    }

    // SplitMix64: a small, fixed generator, so the intervals do not depend on the runtime's System.Random.
    private static ulong Next(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        var z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static string Fixed(double? value) => value is { } number ? number.ToString("0.00", CultureInfo.InvariantCulture) : "—";

    private static string Signed(double value) =>
        (value < -0.0005 ? "-" : "+") + Math.Abs(value).ToString("0.00", CultureInfo.InvariantCulture);

    private static string Percent(double fraction) => Math.Round(fraction * 100, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static string Money(double value, string currency) =>
        (currency == "USD" ? "$" : currency + " ") + value.ToString("0.0000", CultureInfo.InvariantCulture);

    private static string Escape(string text) => text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal);
}
