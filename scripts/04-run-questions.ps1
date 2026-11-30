#Requires -Version 7.6
<#
.SYNOPSIS
  Ask one version a whole question set, so its traces are ready to study.
.DESCRIPTION
  The PowerShell twin of scripts/04-run-questions.sh. Run it with: pwsh -File scripts/04-run-questions.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Set = 'exploring',
    [string] $Label = 'v1',
    [string] $Repeats = '3',
    [string] $Parallel = '1',
    [string] $Limit,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Ask one version a whole question set, so its traces are ready to study.

Usage: pwsh -File scripts/04-run-questions.ps1 [-Set exploring|training|testing] [-Label v1]
                                               [-Repeats N] [-Parallel N] [-Limit N]
                                               [-Environment contoso-travel-NNNNNN]

Defaults: -Set exploring -Label v1 -Repeats 3 -Parallel 1.
Running each question three times gives Insights and the scorecard draft a
steady picture instead of one lucky (or unlucky) answer. -Parallel 2 or 3
finishes sooner; timings get a little noisier because answers share capacity.

Each question uses a fresh conversation pinned to that version, so the portal
is never switched. Answers, timings, and a per-level summary are saved under
.azure/<environment>/questions/. This makes billable model calls. The questions
are asked by src/scripts/run-questions.cs.
'@
if ($Help) {
    Write-Host $usage
    exit 0
}
if ($UnknownArguments) {
    [Console]::Error.WriteLine("Unknown argument: $($UnknownArguments[0])")
    [Console]::Error.WriteLine($usage)
    exit 2
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    if ($Set -cnotin 'exploring', 'training', 'testing') {
        Exit-Script 2 "Unknown set $Set."
    }
    Get-LabelKey $Label | Out-Null

    $session = Use-Environment $Environment
    $version = Get-VersionFor $Label
    if (-not $version) {
        Exit-Script 9 "$Label has not been built yet in $($session.Name)."
    }

    Write-Host "Asking contoso-travel v$version ($Label) the $Set questions, $Repeats time(s) each."
    $arguments = @('--set', $Set, '--version', $version, '--repeats', $Repeats, '--parallel', $Parallel)
    if ($Limit) {
        $arguments += @('--limit', $Limit)
    }
    Invoke-ContosoApp run-questions $arguments | Out-Null
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    Write-Host 'Wait a few minutes for traces to arrive before running Insights.'
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
