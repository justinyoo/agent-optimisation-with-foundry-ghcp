using ContosoTravel.Agent.Tools;
using Xunit;

namespace ContosoTravel.Tests.Agent;

public sealed class FixtureStoreTests
{
    [Fact]
    public void Fixture_root_prefers_the_variable_then_the_packaged_copy_then_repository_data()
    {
        var sandbox = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"fixture-roots-{Guid.NewGuid():N}")).FullName;
        try
        {
            var app = Directory.CreateDirectory(Path.Combine(sandbox, "src", "app")).FullName;
            var repository = Directory.CreateDirectory(Path.Combine(sandbox, "data", "fixtures")).FullName;
            Assert.Equal(repository, FixtureStore.ResolveRoot(null, app));

            var packaged = Directory.CreateDirectory(Path.Combine(app, "fixtures")).FullName;
            Assert.Equal(packaged, FixtureStore.ResolveRoot(Path.Combine(sandbox, "missing"), app));

            var configured = Directory.CreateDirectory(Path.Combine(sandbox, "configured")).FullName;
            Assert.Equal(configured, FixtureStore.ResolveRoot(configured, app));
        }
        finally
        {
            Directory.Delete(sandbox, recursive: true);
        }
    }

    [Fact]
    public void Missing_fixtures_list_every_checked_path()
    {
        var root = Path.GetPathRoot(AppContext.BaseDirectory)!;
        var app = Path.Combine(root, $"no-such-{Guid.NewGuid():N}", "app");
        var configured = Path.Combine(root, $"no-such-{Guid.NewGuid():N}");

        var error = Assert.Throws<DirectoryNotFoundException>(() => FixtureStore.ResolveRoot(configured, app));

        Assert.Contains(configured, error.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(app, "fixtures"), error.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(app, "data", "fixtures"), error.Message, StringComparison.Ordinal);
    }
}
