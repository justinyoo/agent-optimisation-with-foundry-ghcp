using System.Diagnostics;
using System.Text;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class OptimizeScriptTests
{
    // azd ai agent optimize writes the job's starting point into .agent_configs/baseline on submit and apply. Every
    // version deploys from its own folder, so the script must put back each folder azd changed, even when the job
    // starts from another folder (here v3, built from cand_x).
    [Theory]
    [InlineData("bash", "submit")]
    [InlineData("pwsh", "submit")]
    [InlineData("bash", "apply")]
    [InlineData("pwsh", "apply")]
    public async Task KeepsEveryConfigFolderAzdRewrites(string shell, string phase)
    {
        var repo = Directory.CreateTempSubdirectory("contoso-optimize-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, "scripts"));
            foreach (var name in new[] { "_common.sh", "_common.ps1", "10-optimize.sh", "10-optimize.ps1" })
                File.Copy(Path.Combine(RepositoryPaths.FindRoot(), "scripts", name), Path.Combine(repo, "scripts", name));
            var configs = Path.Combine(repo, "src", "agent", ".agent_configs");
            var original = new Dictionary<string, string>
            {
                ["baseline/instructions.md"] = "Day-one instructions.\n",
                ["baseline/metadata.yaml"] = "model: gpt-5.4\ninstruction_file: instructions.md\n",
                ["cand_x/instructions.md"] = "Round-one candidate.\n",
                ["cand_x/metadata.yaml"] = "model: model-router\ninstruction_file: instructions.md\n",
            };
            foreach (var (path, text) in original)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(configs, path))!);
                File.WriteAllText(Path.Combine(configs, path), text);
            }
            File.WriteAllText(Path.Combine(repo, "azure.yaml"), "name: contoso-travel\n");
            var state = Path.Combine(repo, ".azure", "contoso-travel-123456", "optimizer");
            Directory.CreateDirectory(state);
            if (phase == "apply")
                File.WriteAllText(Path.Combine(state, "from-label.txt"), "v3\n");

            var (code, output) = await RunAsync(shell, repo, phase);

            Assert.True(code == 0, $"{shell}/{phase}: exit {code}\n{output}");
            foreach (var (path, text) in original)
                Assert.True(text == File.ReadAllText(Path.Combine(configs, path)), $"{shell}/{phase}: {path} changed\n{output}");
            Assert.Contains("Kept .agent_configs/baseline as it was", output);
            if (phase == "submit")
            {
                Assert.Equal("opt_test123\n", File.ReadAllText(Path.Combine(state, "operation-id.txt")));
                Assert.Equal("v3\n", File.ReadAllText(Path.Combine(state, "from-label.txt")));
            }
            else
            {
                Assert.Equal("The candidate.", File.ReadAllText(Path.Combine(configs, "cand_new", "instructions.md")).TrimEnd());
                Assert.Equal("v3\n", File.ReadAllText(Path.Combine(state, "candidates", "cand_new.from-label")));
            }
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

    private static async Task<(int Code, string Output)> RunAsync(string shell, string repo, string phase)
    {
        var executable = shell == "bash" && !OperatingSystem.IsWindows() ? "/bin/bash" : shell;
        var start = new ProcessStartInfo(executable)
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
            var run = phase == "submit" ? "submit -FromLabel v3" : "apply -Candidate cand_new";
            var command = $"{PowerShellMock}\n& ./scripts/10-optimize.ps1 {run}\nexit $LASTEXITCODE\n";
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
            var run = phase == "submit" ? "submit --from-label v3" : "apply --candidate cand_new";
            var script = $"{BashMock}\nsource scripts/10-optimize.sh {run}\n".ReplaceLineEndings("\n");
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

    private const string BashMock = """
        az() { return 0; }
        azd() {
          case "${1:-} ${2:-}" in
            "env get-value")
              case "${3:-}" in
                AZURE_ENV_NAME) echo contoso-travel-123456 ;;
                AZURE_RESOURCE_GROUP) echo rg-contoso-travel-123456 ;;
                AZURE_SUBSCRIPTION_ID) echo sub ;;
                AGENT_CONTOSO_TRAVEL_VERSION) echo 7 ;;
                *) return 1 ;;
              esac ;;
            "ai agent")
              # Like the real azd: submit and apply write the job's starting point into .agent_configs/baseline.
              printf 'model: model-router\ninstruction_file: instructions.md\n' > .agent_configs/baseline/metadata.yaml
              printf 'Round-one candidate.\n' > .agent_configs/baseline/instructions.md
              if [[ "${4:-}" == apply ]]; then
                mkdir -p .agent_configs/cand_new
                printf 'model: model-router\ninstruction_file: instructions.md\n' > .agent_configs/cand_new/metadata.yaml
                printf 'The candidate.\n' > .agent_configs/cand_new/instructions.md
              else
                echo 'Optimization job submitted: opt_test123'
              fi ;;
          esac
          return 0
        }
        dotnet() {
          case "$*" in
            *config-info.cs*"--query key") echo V3 ;;
            *config-info.cs*"--query version,model,config") printf '5\nmodel-router\ncand_x\n' ;;
            *config-info.cs*"--query version") echo 5 ;;
            *optimize-request.cs*) echo '{}' ;;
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
            $line = $args -join ' '
            if ($line -like 'env get-value *') {
                switch ($args[2]) {
                    'AZURE_ENV_NAME' { 'contoso-travel-123456' }
                    'AZURE_RESOURCE_GROUP' { 'rg-contoso-travel-123456' }
                    'AZURE_SUBSCRIPTION_ID' { 'sub' }
                    'AGENT_CONTOSO_TRAVEL_VERSION' { '7' }
                    default { $global:LASTEXITCODE = 1 }
                }
            }
            elseif ($line -like 'ai agent optimize*') {
                # Like the real azd: submit and apply write the job's starting point into .agent_configs/baseline.
                Set-Content -LiteralPath .agent_configs/baseline/metadata.yaml -Value "model: model-router`ninstruction_file: instructions.md"
                Set-Content -LiteralPath .agent_configs/baseline/instructions.md -Value 'Round-one candidate.'
                if ($line -like 'ai agent optimize apply *') {
                    New-Item -ItemType Directory -Force -Path .agent_configs/cand_new | Out-Null
                    Set-Content -LiteralPath .agent_configs/cand_new/metadata.yaml -Value "model: model-router`ninstruction_file: instructions.md"
                    Set-Content -LiteralPath .agent_configs/cand_new/instructions.md -Value 'The candidate.'
                }
                else {
                    'Optimization job submitted: opt_test123'
                }
            }
        }
        function global:dotnet {
            $global:LASTEXITCODE = 0
            $line = $args -join ' '
            if ($line -like '*config-info.cs* --query key') { 'V3' }
            elseif ($line -like '*config-info.cs* --query version,model,config') { '5'; 'model-router'; 'cand_x' }
            elseif ($line -like '*config-info.cs* --query version') { '5' }
            elseif ($line -like '*optimize-request.cs*') { '{}' }
            else {
                [Console]::Error.WriteLine("Unexpected: dotnet $line")
                $global:LASTEXITCODE = 9
            }
        }
        """;
}
