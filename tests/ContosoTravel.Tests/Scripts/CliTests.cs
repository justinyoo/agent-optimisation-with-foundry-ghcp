using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class CliTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("contoso-cli-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Resolve_SearchesPathInOrderAndTriesPathExtOnWindows()
    {
        var tool = Path.Combine(folder, OperatingSystem.IsWindows() ? "tool.cmd" : "tool");
        File.WriteAllText(tool, "");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var searchPath = string.Join(Path.PathSeparator, Path.Combine(folder, "missing"), folder);

        Assert.Equal(tool, Cli.Resolve("tool", searchPath, ".COM;.EXE;.BAT;.CMD"));
        Assert.Null(Cli.Resolve("other", searchPath, ".COM;.EXE;.BAT;.CMD"));
    }

    [Fact]
    public async Task RunAsync_PassesCmdMetacharactersToBatchFilesUnchanged()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Batch files exist only on Windows.");
        var batch = Path.Combine(folder, "echo args.cmd");
        // Like az.cmd, expand %* inside a parenthesized block, where an unquoted ) or & would break the command.
        File.WriteAllText(batch, "@IF EXIST \"%~f0\" (\r\n  echo %*\r\n)\r\n");

        var result = await Cli.RunAsync(batch, ["a&b", "x|y", "(z)", "100%", "%PATH%", "^", "", @"trail\"], cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.FailureMessage());
        Assert.Equal("\"a&b\" \"x|y\" \"(z)\" \"100%\" \"%PATH%\" \"^\" \"\" \"trail\\\\\"", result.StdOut.TrimEnd());
    }

    [Fact]
    public async Task RunAsync_ReportsATimeoutInsteadOfWaiting()
    {
        var (command, arguments) = OperatingSystem.IsWindows() ? ("ping", new[] { "-n", "30", "127.0.0.1" }) : ("sleep", new[] { "30" });

        var result = await Cli.RunAsync(command, arguments, new CliOptions { Timeout = TimeSpan.FromSeconds(1) }, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.False(result.Succeeded);
        Assert.InRange(result.Elapsed, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(15));
    }

    [Fact]
    public void FailureMessage_KeepsOnlyTheTextOfAzdJsonMessages()
    {
        var noProject = new CliResult("azd env list", 1, "", "{\"type\":\"consoleMessage\",\"data\":{\"message\":\"\\nERROR: no project exists; to create a new project, run `azd init`\\n\"}}\n", false, TimeSpan.Zero);
        var noEnvironment = new CliResult("azd env get-values", 1, "", "{\"error\":\"environment does not exist: environment not found\",\"suggestion\":\"Run 'azd env new \\u003cname\\u003e' to create an environment.\"}\n", false, TimeSpan.Zero);

        Assert.Equal("azd env list exited with code 1: no project exists; to create a new project, run `azd init`", noProject.FailureMessage());
        Assert.Equal("azd env get-values exited with code 1: environment does not exist: environment not found. Run 'azd env new <name>' to create an environment.", noEnvironment.FailureMessage());
    }
}
