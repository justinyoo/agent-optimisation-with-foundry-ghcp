#Requires -Version 7.6
<#
.SYNOPSIS
  azd postprovision hook (azure.yaml). Waits until the Foundry project's data plane accepts the signed-in account.
.DESCRIPTION
  Runs src/scripts/foundry-ready.cs for up to 10 minutes. A new project and new role assignments take minutes to
  settle, and the agent deploy that follows fails until they do. Read-only and without prompts; the hook never calls
  scripts/ and finds the repository from its own location.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_NOLOGO = '1'

dotnet run --file (Join-Path $repoRoot 'src/scripts/foundry-ready.cs') -- --timeout 600 | Out-Null
$status = $LASTEXITCODE
if ($status -ne 0) {
    [Console]::Error.WriteLine("The Foundry project is not ready for the agent deploy (exit code $status). Fix the problem above, or wait for new role assignments to propagate, then run: azd provision")
    exit $status
}
