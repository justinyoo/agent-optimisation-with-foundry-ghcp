using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Shared;

public sealed class RepositoryPathsTests : IDisposable
{
    private readonly string outside = Directory.CreateTempSubdirectory("contoso-paths-").FullName;

    public void Dispose() => Directory.Delete(outside, recursive: true);

    [Fact]
    public void FindRoot_WalksUpToTheFolderWithTheSolutionFile()
    {
        var root = RepositoryPaths.FindRoot();

        Assert.True(File.Exists(Path.Combine(root, RepositoryPaths.SolutionFileName)));
        Assert.Equal(root, RepositoryPaths.FindRoot(root + Path.DirectorySeparatorChar));
        Assert.Equal(root, RepositoryPaths.FindRoot(Path.Combine(root, "data", "questions", "testing.jsonl")));
    }

    [Fact]
    public void FindRoot_NamesTheStartWhenNoFolderAboveHasTheSolutionFile()
    {
        Assert.Null(RepositoryPaths.TryFindRoot(outside));

        var error = Assert.Throws<DirectoryNotFoundException>(() => RepositoryPaths.FindRoot(outside));

        Assert.StartsWith($"Could not find ContosoTravel.slnx in {outside} or any folder above.", error.Message);
    }
}
