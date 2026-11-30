using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Tests.Agent;

/// <summary>The repository's real fixtures, as the Python agent tests used them.</summary>
internal static class AgentFixtures
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static FixtureStore Store { get; } = new(Path.Combine(RepositoryRoot, "data", "fixtures"));

    public static string[] Ids(JsonArray items) => [.. items.Select(item => item!["id"]!.GetValue<string>())];

    public static HashSet<string> CitedRuleIds(JsonObject result) =>
        [.. result["cited_rule_ids"]!.AsArray().Select(id => id!.GetValue<string>())];

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ContosoTravel.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"ContosoTravel.slnx was not found above {AppContext.BaseDirectory}.");
    }
}
