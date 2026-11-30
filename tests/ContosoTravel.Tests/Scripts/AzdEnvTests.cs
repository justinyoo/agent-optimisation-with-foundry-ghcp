using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class AzdEnvTests
{
    [Fact]
    public void Lookups_PreferAzdValuesThenEnvironmentVariables_AndNameMissingKeys()
    {
        var prefix = $"CONTOSO_TEST_{Guid.NewGuid():N}_";
        Environment.SetEnvironmentVariable(prefix + "BOTH", "from-process");
        Environment.SetEnvironmentVariable(prefix + "PROCESS_ONLY", "from-process");
        try
        {
            var loaded = new AzdEnv("contoso-travel-123456", null, new Dictionary<string, string> { [prefix + "BOTH"] = "from-azd", [prefix + "EMPTY"] = "" }, error: null);
            var unavailable = new AzdEnv(null, null, new Dictionary<string, string>(), "No azd environment is selected in this project.");

            Assert.Equal("from-azd", loaded.TryGet(prefix + "BOTH"));
            Assert.Equal("from-process", loaded.TryGet(prefix + "PROCESS_ONLY"));
            Assert.Equal("from-process", unavailable.TryGet(prefix + "PROCESS_ONLY"));
            Assert.Equal("fallback", loaded.Get(prefix + "EMPTY", "fallback"));
            var missing = Assert.Throws<AzdEnvException>(() => loaded.Require(prefix + "EMPTY"));
            Assert.Equal(2, missing.ExitCode);
            Assert.Contains($"azd env set {prefix}EMPTY <value>", missing.Message);
            var notLoaded = Assert.Throws<AzdEnvException>(() => unavailable.Require(prefix + "EMPTY"));
            Assert.Contains("No azd environment is selected in this project. Run from the repository folder and select the session environment first: azd env select <name>", notLoaded.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(prefix + "BOTH", null);
            Environment.SetEnvironmentVariable(prefix + "PROCESS_ONLY", null);
        }
    }
}
