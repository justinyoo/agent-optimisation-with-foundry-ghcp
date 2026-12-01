using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ContosoTravel.Shared;

/// <summary>
/// The three question sets in <c>data/questions</c>: exploring (study v1 and practice), training (teach the
/// smaller model), and testing (score every version). Each set has one job, and the sets never share a question.
/// </summary>
/// <remarks>
/// A port of <c>src/scripts/questions.py</c>. <see cref="Validate(string)"/> returns the problems instead of exiting,
/// with the Python messages, except that a test-only mention lists the terms rather than regular expressions.
/// </remarks>
/// <param name="Exploring">36 questions; the first 24 (eight per level) are the optimizer's practice questions.</param>
/// <param name="Training">48 questions for collecting v1 answers to teach the smaller model.</param>
/// <param name="Testing">24 questions kept aside to score every version the same way.</param>
public sealed record QuestionSets(IReadOnlyList<Question> Exploring, IReadOnlyList<Question> Training, IReadOnlyList<Question> Testing)
{
    /// <summary>The set names in order.</summary>
    public static IReadOnlyList<string> Names { get; } = ["exploring", "training", "testing"];

    /// <summary>The question levels in order.</summary>
    public static IReadOnlyList<string> Levels { get; } = ["easy", "medium", "hard"];

    /// <summary>The exploring questions the portal offers as sample prompts.</summary>
    public static IReadOnlyList<string> PortalIds { get; } = ["HERO-01", "BLOCK-01", "EVIDENCE-01", "ACCESS-01"];

    /// <summary>The number of questions in each set.</summary>
    public static IReadOnlyDictionary<string, int> Sizes { get; } = new ReadOnlyDictionary<string, int>(new OrderedDictionary<string, int>
    {
        ["exploring"] = 36,
        ["training"] = 48,
        ["testing"] = 24,
    });

    /// <summary>Scenarios reserved for testing, by family; none of these terms may appear in exploring or training.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> TestOnly { get; } = new ReadOnlyDictionary<string, IReadOnlyList<string>>(new OrderedDictionary<string, IReadOnlyList<string>>
    {
        ["toronto"] = ["Toronto", "YYZ", "FL-011", "FL-012", "HT-011", "HT-012"],
        ["chicago"] = ["Chicago", "CHI", "FL-015", "HT-013", "CR-007"],
        ["san-francisco"] = ["San Francisco", "SFO", "FL-013", "FL-014", "HT-014", "CR-009", "Union Square"],
        ["madrid"] = ["Madrid", "MAD", "FL-020", "HT-016", "CR-014", "Retiro"],
        ["zurich"] = ["Zurich", "ZRH", "FL-022", "HT-018", "CR-016", "Bahnhof"],
        ["tokyo"] = ["Tokyo", "TYO", "FL-023", "HT-020"],
        ["rec-003"] = ["REC-003"],
        ["rec-004"] = ["REC-004"],
    });

    private const int PracticeQuestions = 24;

    private static readonly (string Term, Regex Pattern)[] TestOnlyPatterns =
        [.. TestOnly.Values.SelectMany(terms => terms).Select(term => (term, new Regex($@"\b{Regex.Escape(term)}\b", RegexOptions.CultureInvariant)))];

    /// <summary>The set called <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="name"/> is not one of <see cref="Names"/>.</exception>
    public IReadOnlyList<Question> this[string name] => name switch
    {
        "exploring" => Exploring,
        "training" => Training,
        "testing" => Testing,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, $"Expected one of: {string.Join(", ", Names)}."),
    };

    /// <summary>The file that holds a set: <c>data/questions/&lt;name&gt;.jsonl</c> under the repository root.</summary>
    public static string PathFor(string repositoryRoot, string name)
    {
        ArgumentNullException.ThrowIfNull(repositoryRoot);
        ArgumentException.ThrowIfNullOrEmpty(name);
        return Path.Combine(repositoryRoot, "data", "questions", name + ".jsonl");
    }

    /// <summary>Reads one set; blank lines are skipped.</summary>
    /// <exception cref="InvalidDataException">A line is not a JSON object; the message starts with <c>&lt;name&gt;.jsonl:&lt;line&gt;</c>.</exception>
    public static IReadOnlyList<Question> LoadSet(string repositoryRoot, string name)
    {
        var rows = new List<Question>();
        var number = 0;
        foreach (var line in File.ReadLines(PathFor(repositoryRoot, name), Encoding.UTF8))
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            JsonElement row;
            try
            {
                row = PythonValues.Parse(line);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{name}.jsonl:{number}: {ex.Message}", ex);
            }

            rows.Add(row.ValueKind == JsonValueKind.Object
                ? new Question(row)
                : throw new InvalidDataException($"{name}.jsonl:{number} must be a JSON object"));
        }

        return [.. rows];
    }

    /// <summary>Reads the three sets without checking them.</summary>
    /// <exception cref="InvalidDataException">A line is not a JSON object.</exception>
    public static QuestionSets Load(string repositoryRoot) =>
        new(LoadSet(repositoryRoot, "exploring"), LoadSet(repositoryRoot, "training"), LoadSet(repositoryRoot, "testing"));

    /// <summary>
    /// Reads the three sets, <c>data/fine-tuning-review.json</c>, and <c>data/portal-prompts.json</c> under the
    /// repository root, and returns every problem; an empty list means the sets are ready.
    /// </summary>
    /// <remarks>A file that cannot be read becomes a problem too, and then the sets are not checked further.</remarks>
    public static IReadOnlyList<string> Validate(string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(repositoryRoot);
        var problems = new List<string>();
        var sets = new Dictionary<string, IReadOnlyList<Question>>();
        foreach (var name in Names)
        {
            Read(() => sets[name] = LoadSet(repositoryRoot, name), problems);
        }

        IReadOnlyList<string> categories = [];
        Read(() => categories = TrainingCategories(Path.Combine(repositoryRoot, "data", "fine-tuning-review.json")), problems);
        PortalPrompts? portalPrompts = null;
        Read(() => portalPrompts = PortalPrompts.Load(Path.Combine(repositoryRoot, "data", "portal-prompts.json")), problems);
        if (problems.Count > 0)
        {
            return problems;
        }

        return new QuestionSets(sets["exploring"], sets["training"], sets["testing"]).Validate(categories, portalPrompts!);
    }

    /// <summary>Checks the sets and returns every problem; an empty list means they are ready.</summary>
    /// <param name="trainingCategories">The categories a training row may use: the keys of <c>minimum_per_category</c> in <c>data/fine-tuning-review.json</c>.</param>
    /// <param name="portalPrompts">The portal's sample prompts; each must equal its exploring question.</param>
    public IReadOnlyList<string> Validate(IEnumerable<string> trainingCategories, PortalPrompts portalPrompts)
    {
        ArgumentNullException.ThrowIfNull(trainingCategories);
        ArgumentNullException.ThrowIfNull(portalPrompts);
        var problems = new List<string>();
        void Require(bool condition, string message)
        {
            if (!condition)
            {
                problems.Add(message);
            }
        }

        foreach (var name in Names)
        {
            var rows = this[name];
            Require(rows.Count == Sizes[name], $"{name} has {rows.Count} questions; expected {Sizes[name]}");
            var ids = rows.Select(row => row.Id).ToList();
            Require(ids.All(id => id.Length > 0) && ids.Distinct(StringComparer.Ordinal).Count() == ids.Count, $"{name} has missing or repeated IDs");
            foreach (var row in rows)
            {
                Require(row.Query.Length > 0 && row.Family.Length > 0, $"{name} {row.Id} needs query and family");
            }
        }

        foreach (var name in (string[])["exploring", "testing"])
        {
            var levels = Tally(this[name].Select(row => row.Level));
            var expected = Sizes[name] / Levels.Count;
            Require(Levels.All(level => CountOf(levels, level) == expected) && levels.Sum(pair => pair.Count) == Sizes[name],
                $"{name} needs {expected} easy, medium, and hard questions; found {PythonRepr.Dict(levels)}");
            foreach (var row in this[name])
            {
                Require(!string.IsNullOrEmpty(row.ExpectedBehavior), $"{name} {row.Id} needs expected_behavior");
            }
        }

        var practice = Exploring.Where(row => row.Practice).ToList();
        var practiceLevels = Tally(practice.Select(row => row.Level));
        var perLevel = PracticeQuestions / Levels.Count;
        Require(practice.Count == PracticeQuestions && Levels.All(level => CountOf(practiceLevels, level) == perLevel),
            $"exploring needs {PracticeQuestions} practice questions, {perLevel} per level; found {PythonRepr.Dict(practiceLevels)}");
        Require(Exploring.Take(practice.Count).All(row => row.Practice), "practice questions must come first in exploring");

        var categories = trainingCategories.ToHashSet(StringComparer.Ordinal);
        foreach (var row in Training)
        {
            Require(row.Category is not null && categories.Contains(row.Category), $"training {row.Id} has unknown category");
            Require(row.Split is "train" or "validation", $"training {row.Id} needs split train or validation");
        }

        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in Names)
        {
            foreach (var row in this[name].Where(row => row.HasTextQuery))
            {
                var key = Normalized(row.Query);
                Require(!seen.TryGetValue(key, out var first), $"{name} {row.Id} repeats {first}");
                seen.TryAdd(key, $"{name} {row.Id}");
            }
        }

        foreach (var row in Testing)
        {
            Require(TestOnly.ContainsKey(row.Family), $"testing {row.Id} uses non-test family {row.Family}");
        }

        foreach (var name in (string[])["exploring", "training"])
        {
            foreach (var row in this[name])
            {
                Require(!TestOnly.ContainsKey(row.Family), $"{name} {row.Id} uses test family {row.Family}");
                var leaked = TestOnlyPatterns.Where(pair => pair.Pattern.IsMatch(row.Query)).Select(pair => pair.Term).ToList();
                Require(leaked.Count == 0, $"{name} {row.Id} mentions a test-only scenario: {PythonRepr.List(leaked)}");
            }
        }

        var exploring = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in Exploring)
        {
            exploring[row.Id] = row.Query;
        }

        var composed = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var prompt in portalPrompts.Prompts)
        {
            composed[prompt.Id] = portalPrompts.Compose(prompt);
        }

        foreach (var (id, message) in composed)
        {
            Require(exploring.GetValueOrDefault(id) == message, $"exploring {id} must match its prompt in data/portal-prompts.json exactly");
        }

        Require(PortalIds.All(exploring.ContainsKey), "exploring must include all four portal prompts");
        return problems;
    }

    /// <summary>
    /// One line per set with its size and its questions per level or category, as <c>src/scripts/questions.py</c>
    /// printed them, for example <c>testing: 24 questions {'easy': 8, 'hard': 8, 'medium': 8}</c>.
    /// </summary>
    public IEnumerable<string> Describe() => Names.Select(name =>
        $"{name}: {this[name].Count} questions {PythonRepr.Dict(Tally(this[name].Select(row => row.Group)).OrderBy(pair => pair.Key, StringComparer.Ordinal))}");

    private static IReadOnlyList<string> TrainingCategories(string path) =>
        PythonValues.Get(PythonValues.ReadFile(path), "minimum_per_category") is { ValueKind: JsonValueKind.Object } minimums
            ? [.. minimums.EnumerateObject().Select(category => category.Name)]
            : throw new InvalidDataException($"{path} needs a minimum_per_category object.");

    private static void Read(Action read, List<string> problems)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            problems.Add(ex.Message);
        }
    }

    // Python's " ".join(text.casefold().split()); lowercasing matches casefold for the English question text.
    private static string Normalized(string text) =>
        string.Join(' ', text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // A Python Counter: counts in order of first appearance, with null for a missing value.
    private static List<(string? Key, int Count)> Tally(IEnumerable<string?> keys)
    {
        var counts = new List<(string? Key, int Count)>();
        foreach (var key in keys)
        {
            var index = counts.FindIndex(pair => pair.Key == key);
            if (index < 0)
            {
                counts.Add((key, 1));
            }
            else
            {
                counts[index] = (key, counts[index].Count + 1);
            }
        }

        return counts;
    }

    private static int CountOf(List<(string? Key, int Count)> counts, string key) =>
        counts.FirstOrDefault(pair => pair.Key == key).Count;
}
