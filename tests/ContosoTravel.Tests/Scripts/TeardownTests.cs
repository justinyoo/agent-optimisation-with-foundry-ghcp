using System.Diagnostics;
using System.Text;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class TeardownTests
{
    [Theory]
    [InlineData("success", 0, "Limited success")]
    [InlineData("timeout", 0, "Limited success")]
    [InlineData("gone", 0, "Deleted and purged")]
    [InlineData("gone_failure", 7, "azd down failed")]
    [InlineData("azd_failure", 6, "another failure")]
    [InlineData("mixed", 6, "another failure")]
    [InlineData("unknown", 6, "another failure")]
    [InlineData("exists_failure", 6, "Could not")]
    [InlineData("exists_invalid", 6, "resource group")]
    [InlineData("list_failure", 6, "Could not list")]
    [InlineData("empty", 6, "none listed")]
    [InlineData("extra", 6, "Microsoft.Storage")]
    [InlineData("orphan", 6, "another failure")]
    [InlineData("account_only", 0, "Limited success")]
    [InlineData("project_only", 6, "another failure")]
    [InlineData("kind_failure", 6, "Could not verify")]
    [InlineData("kind_other", 6, "account")]
    [InlineData("deployment_failure", 6, "Could not verify model deployments")]
    [InlineData("deployment", 6, "Model deployments remain")]
    [InlineData("unsafe_environment", 3, "Refusing environment")]
    [InlineData("unsafe_group", 3, "unsafe resource group")]
    public async Task VerifiesCleanupWithoutCallingAzure(string scenario, int expectedCode, string expectedText)
    {
        foreach (var shell in new[] { "bash", "pwsh" })
        {
            var executable = shell == "bash" && !OperatingSystem.IsWindows() ? "/bin/bash" : shell;
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = RepositoryPaths.FindRoot(),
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
                start.ArgumentList.Add("-NoProfile");
                start.ArgumentList.Add("-OutputFormat");
                start.ArgumentList.Add("Text");
                start.ArgumentList.Add("-EncodedCommand");
                start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(PowerShellMock)));
            }
            start.Environment["SCENARIO"] = scenario;
            using var process = Process.Start(start)!;
            var cancellationToken = TestContext.Current.CancellationToken;
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            if (shell == "bash")
                await process.StandardInput.WriteAsync(
                    $"export SCENARIO={scenario}\n{BashMock.ReplaceLineEndings("\n")}".AsMemory(), cancellationToken);
            process.StandardInput.Close();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            var output = await stdout + await stderr;
            Assert.True(process.ExitCode == expectedCode, $"{shell}/{scenario}: exit {process.ExitCode}, expected {expectedCode}\n{output}");
            Assert.Contains(expectedText.ToLowerInvariant(), output.ToLowerInvariant());
            if (scenario.StartsWith("unsafe_", StringComparison.Ordinal))
                Assert.DoesNotContain("Deleting all resources and deployed code", output);
        }
    }

    private const string BashMock = """
        azd() {
          case "$1 $2" in
            "env get-value")
              case "$3" in
                AZURE_ENV_NAME)
                  if [[ "$SCENARIO" == unsafe_environment ]]; then echo production; else echo contoso-travel-123456; fi ;;
                AZURE_RESOURCE_GROUP)
                  if [[ "$SCENARIO" == unsafe_group ]]; then echo rg-other; else echo rg-contoso-travel-123456; fi ;;
                AZURE_SUBSCRIPTION_ID) echo sub ;;
              esac ;;
            "down --force")
              echo 'Deleting all resources and deployed code on Azure (azd down)'
              if [[ "$SCENARIO" == timeout || "$SCENARIO" == mixed || "$SCENARIO" == unknown ]]; then
                echo '(x) Failed: Failed deleting resource group rg-contoso-travel-123456'
                echo 'ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: GET url'
                echo 'ERROR CODE: ResourceGroupDeletionTimeout'
                echo '--------------------------------------------------------------------------------'
                echo '{'
                echo '  "error": {'
                echo '    "code": "ResourceGroupDeletionTimeout",'
                echo '    "message": "Deletion of resource group did not finish.",'
                echo '    "details": ['
                echo '      {'
                echo '        "target": "/subscriptions/sub/resourceGroups/rg-contoso-travel-123456/providers/Microsoft.CognitiveServices/accounts/cog/projects/proj",'
                echo '        "message": "{\"error\":{\"code\":\"CannotDeleteDefaultProject\",\"message\":\"Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.\"}}"'
                echo '      }'
                echo '    ]'
                echo '  }'
                echo '}'
                [[ "$SCENARIO" != mixed ]] || echo 'ERROR: predown hook failed'
                [[ "$SCENARIO" != unknown ]] || echo 'Permission denied'
                return 1
              fi
              if [[ "$SCENARIO" == azd_failure || "$SCENARIO" == gone_failure ]]; then
                echo 'ERROR: predown hook failed'; return 7
              fi ;;
          esac
          return 0
        }
        az() {
          case "$1 $2 $3 $4" in
            "account show "* ) echo subscription ;;
            "group exists "* )
              [[ "$SCENARIO" != exists_failure ]] || return 1
              if [[ "$SCENARIO" == gone || "$SCENARIO" == gone_failure ]]; then echo false
              elif [[ "$SCENARIO" == exists_invalid ]]; then echo unknown
              else echo true; fi ;;
            "resource list "* )
              [[ "$SCENARIO" != list_failure ]] || return 1
              [[ "$SCENARIO" != empty ]] || return 0
              local base="/subscriptions/sub/resourceGroups/rg-contoso-travel-123456/providers/Microsoft.CognitiveServices/accounts"
              [[ "$SCENARIO" == project_only ]] || printf 'Microsoft.CognitiveServices/accounts\t%s/cog\n' "$base"
              if [[ "$SCENARIO" == orphan ]]; then
                printf 'Microsoft.CognitiveServices/accounts/projects\t%s/other/projects/proj\n' "$base"
              elif [[ "$SCENARIO" != account_only ]]; then
                printf 'Microsoft.CognitiveServices/accounts/projects\t%s/cog/projects/proj\n' "$base"
              fi
              [[ "$SCENARIO" != extra ]] || printf 'Microsoft.Storage/storageAccounts\t%s/storage\n' "$base" ;;
            "cognitiveservices account show "* )
              # Like the real az: this command has no --ids option and needs the name and resource group.
              [[ " $* " == *" --name cog "* && " $* " == *" --resource-group rg-contoso-travel-123456 "* \
                && " $* " == *" --subscription sub "* ]] \
                || { echo 'ERROR: the following arguments are required: --resource-group/-g, --name/-n' >&2; return 2; }
              [[ "$SCENARIO" != kind_failure ]] || return 1
              if [[ "$SCENARIO" == kind_other ]]; then echo OpenAI; else echo AIServices; fi ;;
            "cognitiveservices account deployment list")
              [[ "$SCENARIO" != deployment_failure ]] || return 1
              [[ "$SCENARIO" != deployment ]] || echo model ;;
          esac
          return 0
        }
        source scripts/12-teardown.sh --yes

        """;

    private const string PowerShellMock = """
        function global:azd {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'env' -and $args[1] -eq 'get-value') {
                switch ($args[2]) {
                    AZURE_ENV_NAME { if ($env:SCENARIO -eq 'unsafe_environment') { 'production' } else { 'contoso-travel-123456' } }
                    AZURE_RESOURCE_GROUP { if ($env:SCENARIO -eq 'unsafe_group') { 'rg-other' } else { 'rg-contoso-travel-123456' } }
                    AZURE_SUBSCRIPTION_ID { 'sub' }
                }
            } elseif ($args[0] -eq 'down') {
                'Deleting all resources and deployed code on Azure (azd down)'
                if ($env:SCENARIO -in @('timeout', 'mixed', 'unknown')) {
                    '(x) Failed: Failed deleting resource group rg-contoso-travel-123456'
                    'ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: GET url'
                    'ERROR CODE: ResourceGroupDeletionTimeout'
                    '--------------------------------------------------------------------------------'
                    '{'
                    '  "error": {'
                    '    "code": "ResourceGroupDeletionTimeout",'
                    '    "message": "Deletion of resource group did not finish.",'
                    '    "details": ['
                    '      {'
                    '        "target": "/subscriptions/sub/resourceGroups/rg-contoso-travel-123456/providers/Microsoft.CognitiveServices/accounts/cog/projects/proj",'
                    '        "message": "{\"error\":{\"code\":\"CannotDeleteDefaultProject\",\"message\":\"Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.\"}}"'
                    '      }'
                    '    ]'
                    '  }'
                    '}'
                    if ($env:SCENARIO -eq 'mixed') { 'ERROR: predown hook failed' }
                    if ($env:SCENARIO -eq 'unknown') { 'Permission denied' }
                    $global:LASTEXITCODE = 1
                } elseif ($env:SCENARIO -in @('azd_failure', 'gone_failure')) {
                    'ERROR: predown hook failed'
                    $global:LASTEXITCODE = 7
                }
            }
        }
        function global:az {
            $global:LASTEXITCODE = 0
            if ($args[0] -eq 'account') { 'subscription' }
            elseif ($args[0] -eq 'group') {
                if ($env:SCENARIO -eq 'exists_failure') { $global:LASTEXITCODE = 1 }
                elseif ($env:SCENARIO -in @('gone', 'gone_failure')) { 'false' }
                elseif ($env:SCENARIO -eq 'exists_invalid') { 'unknown' }
                else { 'true' }
            } elseif ($args[0] -eq 'resource') {
                if ($env:SCENARIO -eq 'list_failure') { $global:LASTEXITCODE = 1 }
                elseif ($env:SCENARIO -ne 'empty') {
                    $base = '/subscriptions/sub/resourceGroups/rg-contoso-travel-123456/providers/Microsoft.CognitiveServices/accounts'
                    if ($env:SCENARIO -ne 'project_only') { "Microsoft.CognitiveServices/accounts`t$base/cog" }
                    if ($env:SCENARIO -eq 'orphan') { "Microsoft.CognitiveServices/accounts/projects`t$base/other/projects/proj" }
                    elseif ($env:SCENARIO -ne 'account_only') { "Microsoft.CognitiveServices/accounts/projects`t$base/cog/projects/proj" }
                    if ($env:SCENARIO -eq 'extra') { "Microsoft.Storage/storageAccounts`t$base/storage" }
                }
            } elseif ($args[2] -eq 'show') {
                # Like the real az: this command has no --ids option and needs the name and resource group.
                $named = @{}
                for ($i = 3; $i -lt $args.Count - 1; $i++) { if ("$($args[$i])".StartsWith('--')) { $named["$($args[$i])"] = "$($args[$i + 1])" } }
                if ($named['--name'] -ne 'cog' -or $named['--resource-group'] -ne 'rg-contoso-travel-123456' -or $named['--subscription'] -ne 'sub') {
                    [Console]::Error.WriteLine('ERROR: the following arguments are required: --resource-group/-g, --name/-n')
                    $global:LASTEXITCODE = 2
                }
                elseif ($env:SCENARIO -eq 'kind_failure') { $global:LASTEXITCODE = 1 }
                elseif ($env:SCENARIO -eq 'kind_other') { 'OpenAI' }
                else { 'AIServices' }
            } elseif ($args[2] -eq 'deployment') {
                if ($env:SCENARIO -eq 'deployment_failure') { $global:LASTEXITCODE = 1 }
                elseif ($env:SCENARIO -eq 'deployment') { 'model' }
            }
        }
        & ./scripts/12-teardown.ps1 -Yes
        exit $LASTEXITCODE
        """;
}
