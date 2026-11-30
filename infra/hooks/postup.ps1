#Requires -Version 7.6
<#
.SYNOPSIS
  azd postup hook (azure.yaml). Checks the deployment azd up just finished.
.DESCRIPTION
  Runs src/scripts/check-deployment.cs, the same checks as scripts/03-check except traces: nothing has called the
  agent yet. The new agent version, the new portal revision, and the portal's health can need a few minutes to
  settle, so while those are the only failures (the app reports them as retryable) the hook checks again every 15
  seconds for up to 3 minutes. Read-only and without prompts; the hook never calls scripts/ and finds the repository
  from its own location.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_NOLOGO = '1'
$waitSeconds = 180
$intervalSeconds = 15

$clock = [Diagnostics.Stopwatch]::StartNew()
for ($attempt = 1; ; $attempt++) {
    $retryable = [string](dotnet run --file (Join-Path $repoRoot 'src/scripts/check-deployment.cs') -- --skip traces --query retryable)
    $status = $LASTEXITCODE
    if ($status -eq 0) {
        exit 0
    }
    $elapsed = [int]$clock.Elapsed.TotalSeconds
    if ($retryable -ne 'true' -or $elapsed + $intervalSeconds -gt $waitSeconds) {
        break
    }
    Write-Host "The deployment is still settling (check $attempt, $elapsed s so far); checking again in $intervalSeconds s."
    Start-Sleep -Seconds $intervalSeconds
}

if ($retryable -eq 'true') {
    [Console]::Error.WriteLine("The deployment did not settle within $waitSeconds seconds.")
}
[Console]::Error.WriteLine("The deployment check failed (exit code $status). Fix the failures above, then check again: pwsh -File scripts/03-check.ps1")
exit $status
