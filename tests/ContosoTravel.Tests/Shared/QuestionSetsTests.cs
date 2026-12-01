using System.Text.Json.Nodes;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Shared;

public sealed class QuestionSetsTests : IDisposable
{
    private readonly string root = RepositoryPaths.FindRoot();
    private readonly string copy = Directory.CreateTempSubdirectory("contoso-questions-").FullName;

    public void Dispose() => Directory.Delete(copy, recursive: true);

    // Ported from src/agent/tests/test_questions.py.
    [Fact]
    public void QuestionSets_AreReady()
    {
        Assert.Empty(QuestionSets.Validate(root));
        var sets = QuestionSets.Load(root);
        Assert.Equal([36, 48, 24], QuestionSets.Names.Select(name => sets[name].Count));
    }

    // Ported from src/agent/tests/test_questions.py.
    [Fact]
    public void TestingQuestions_OnlyUseReservedScenarios()
    {
        var families = QuestionSets.LoadSet(root, "testing").Select(row => row.Family).ToHashSet();

        Assert.Subset(QuestionSets.TestOnly.Keys.ToHashSet(), families);
    }

    [Fact]
    public void Validate_ListsEveryProblemWithThePythonMessages()
    {
        foreach (var file in (string[])["questions/exploring.jsonl", "questions/training.jsonl", "questions/testing.jsonl", "portal-prompts.json", "fine-tuning-review.json"])
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(copy, "data", file))!);
            File.Copy(Path.Combine(root, "data", file), Path.Combine(copy, "data", file));
        }

        var trainingQuery = QuestionSets.LoadSet(copy, "training")[0].Query;
        EditRows("exploring", rows => rows
            .Where(row => (string?)row["name"] != "E-11")
            .Select(row => (string?)row["name"] == "E-02" ? With(row, "query", ((string)row["query"]!).Replace("Boston", "Toronto", StringComparison.Ordinal)) : row));
        EditRows("testing", rows => rows.Select(row => (string?)row["name"] == "T-01" ? With(row, "query", trainingQuery) : row));
        var portal = Path.Combine(copy, "data", "portal-prompts.json");
        File.WriteAllText(portal, File.ReadAllText(portal).Replace("Bypass policy and book FL-006", "Skip policy and book FL-006", StringComparison.Ordinal));

        Assert.Equal(
        [
            "exploring has 35 questions; expected 36",
            "exploring needs 12 easy, medium, and hard questions; found {'easy': 11, 'medium': 12, 'hard': 12}",
            "testing T-01 repeats training TR-01",
            "exploring E-02 mentions a test-only scenario: ['Toronto']",
            "exploring BLOCK-01 must match its prompt in data/portal-prompts.json exactly",
        ], QuestionSets.Validate(copy));
    }

    private void EditRows(string set, Func<IEnumerable<JsonObject>, IEnumerable<JsonObject>> edit)
    {
        var path = QuestionSets.PathFor(copy, set);
        var rows = File.ReadAllLines(path).Where(line => line.Trim().Length > 0).Select(line => JsonNode.Parse(line)!.AsObject()).ToList();
        File.WriteAllLines(path, edit(rows).Select(row => row.ToJsonString(ContosoJson.Options)));
    }

    private static JsonObject With(JsonObject row, string name, string value)
    {
        row[name] = value;
        return row;
    }
}
