#Requires -Version 7.6
<#
.SYNOPSIS
  Ask Agent Insights to read recent traces and explain where the agent struggles.
.DESCRIPTION
  The PowerShell twin of scripts/05-insights.sh. Run it with: pwsh -File scripts/05-insights.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Label = 'v1',
    [switch] $Inspect,
    [string] $LookbackHours = '3',
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Ask Agent Insights to read recent traces and explain where the agent struggles.

Usage: pwsh -File scripts/05-insights.ps1 [-Label v1] [-Inspect] [-LookbackHours N] [-Environment contoso-travel-NNNNNN]

By default this starts one Insights run over the last 3 hours of traces using
the insights-judge deployment, waits for it, prints the findings, and saves
them (without IDs) to .azure/<environment>/insights/findings.json so step 06
can use them. -Inspect only reads and saves existing findings.

-Label names whose traces you're checking. v1 saves to findings.json (used by
step 06); any other label saves to findings-<label>.json, so a later check on
v3 never overwrites v1's findings. Insights reads every trace in the window, so
for a later check, run the exploring questions on that version first and use a
short window (for example -LookbackHours 1). The run is driven by
src/scripts/run-agent-insights.cs.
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
    Get-LabelKey $Label | Out-Null

    $session = Use-Environment $Environment
    $stateRoot = $session.StateRoot -replace '\\', '/'
    $version = Get-VersionFor $Label
    if (-not (Test-Path -LiteralPath "$stateRoot/questions/exploring-v$version-latest.json" -PathType Leaf)) {
        Write-Host "Tip: run pwsh -File scripts/04-run-questions.ps1 -Label $Label first so there are fresh traces to read."
    }
    $saveFile = if ($Label -ceq 'v1') { "$stateRoot/insights/findings.json" } else { "$stateRoot/insights/findings-$Label.json" }

    $arguments = @('--lookback-hours', $LookbackHours, '--model-deployment', 'insights-judge', '--project-endpoint', $session.ProjectEndpoint, '--save', $saveFile)
    if (-not $Inspect) {
        $arguments = @('--run') + $arguments
    }
    Invoke-ContosoApp run-agent-insights $arguments | Out-Null
    exit $LASTEXITCODE
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
