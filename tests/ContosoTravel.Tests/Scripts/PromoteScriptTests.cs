using System.Diagnostics;
using System.Text;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class PromoteScriptTests
{
    // Optimizing from v2 gives a v3 that already runs on Model Router, so the router step would deploy a copy of v3. It
    // must stop before it writes a config folder or deploys anything.
    [Theory]
    [InlineData("bash")]
    [InlineData("pwsh")]
    public async Task RouterRefusesAV3AlreadyOnModelRouter(string shell)
    {
        var repo = Directory.CreateTempSubdirectory("contoso-promote-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "scripts"));
            foreach (var name in new[] { "_common.sh", "_common.ps1", "11-promote.sh", "11-promote.ps1" })
                File.Copy(Path.Combine(RepositoryPaths.FindRoot(), "scripts", name), Path.Combine(repo, "scripts", name));

            var (code, output) = await RunAsync(shell, repo);

            Assert.True(code == 9, $"{shell}: exit {code}\n{output}");
            Assert.Contains("v3 already runs on Model Router, so the router step would change nothing.", output);
            Assert.False(Directory.Exists(Path.Combine(repo, "src", "agent", ".agent_configs", "cand_x-router")), $"{shell}: wrote a router config\n{output}");
        }
        finally
        {
            await DeleteFolderAsync(repo);
        }
    }

    // On Windows the shell's child processes, or a virus scan of the new files, can hold the folder for a moment after
    // the shell exits. The folder is only scratch space, so cleanup never fails the test.
    private static async Task DeleteFolderAsync(string path)
    {
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250, CancellationToken.None);
            }
        }
    }

    private static async Task<(int Code, string Output)> RunAsync(string shell, string repo)
    {
        var start = new ProcessStartInfo(ScriptShells.Executable(shell))
        {
            WorkingDirectory = repo,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        if (shell == "bash")
        {
            start.ArgumentList.Add("-s");
        }
        else
        {
            var command = $"{PowerShellMock}\n& ./scripts/11-promote.ps1 router\nexit $LASTEXITCODE\n";
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-OutputFormat");
            start.ArgumentList.Add("Text");
            start.ArgumentList.Add("-EncodedCommand");
            start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(command)));
        }
        using var process = Process.Start(start)!;
        var cancellationToken = TestContext.Current.CancellationToken;
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        if (shell == "bash")
        {
            var script = $"{BashMock}\nsource scripts/11-promote.sh router\n".ReplaceLineEndings("\n");
            await process.StandardInput.WriteAsync(script.AsMemory(), cancellationToken);
        }
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return (process.ExitCode, await stdout + await stderr);
    }

    // v3 is version 4 on model-router, built from cand_x with toolset 1; v3-router is not built yet.
    private const string BashMock = """
        az() { return 0; }
        azd() {
          case "${1:-} ${2:-}" in
            "env get-value")
              case "${3:-}" in
                AZURE_ENV_NAME) echo contoso-travel-123456 ;;
                AZURE_RESOURCE_GROUP) echo rg-contoso-travel-123456 ;;
                AZURE_SUBSCRIPTION_ID) echo sub ;;
                *) return 1 ;;
              esac ;;
          esac
          return 0
        }
        dotnet() {
          case "$*" in
            *config-info.cs*"label v3 --query version,model,config,instruction_name,toolset") printf '4\nmodel-router\ncand_x\ninstructions.md\n1\n' ;;
            *config-info.cs*"label v3-router --query version") ;;
            *) echo "Unexpected: dotnet $*" >&2; return 9 ;;
          esac
        }
        """;

    private const string PowerShellMock = """
        # The scripts check that az, azd, and dotnet are installed; the functions below stand in for them.
        function global:Get-Command {
            [CmdletBinding()]
            param([Parameter(Position = 0)] [string[]] $Name, [Management.Automation.CommandTypes] $CommandType)
            if ($Name -and $Name[0] -in 'az', 'azd', 'dotnet') {
                return [pscustomobject]@{ Name = $Name[0] }
            }
            Microsoft.PowerShell.Core\Get-Command @PSBoundParameters
        }
        function global:az { $global:LASTEXITCODE = 0 }
        function global:azd {
            $global:LASTEXITCODE = 0
            if (($args -join ' ') -like 'env get-value *') {
                switch ($args[2]) {
                    'AZURE_ENV_NAME' { 'contoso-travel-123456' }
                    'AZURE_RESOURCE_GROUP' { 'rg-contoso-travel-123456' }
                    'AZURE_SUBSCRIPTION_ID' { 'sub' }
                    default { $global:LASTEXITCODE = 1 }
                }
            }
        }
        function global:dotnet {
            $global:LASTEXITCODE = 0
            $line = $args -join ' '
            if ($line -like '*config-info.cs* label v3 --query version,model,config,instruction_name,toolset') { '4'; 'model-router'; 'cand_x'; 'instructions.md'; '1' }
            elseif ($line -like '*config-info.cs* label v3-router --query version') { }
            else {
                [Console]::Error.WriteLine("Unexpected: dotnet $line")
                $global:LASTEXITCODE = 9
            }
        }
        """;
}
