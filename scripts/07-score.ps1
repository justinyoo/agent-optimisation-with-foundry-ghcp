#Requires -Version 7.6
<#
.SYNOPSIS
  Score versions on the testing questions with the same scorecard, then compare.
.DESCRIPTION
  The PowerShell twin of scripts/07-score.sh. Run it with: pwsh -File scripts/07-score.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Phase,
    [string] $Label,
    [string] $Repeats = '3',
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Score versions on the testing questions with the same scorecard, then compare.

Usage:
  pwsh -File scripts/07-score.ps1 run -Label v1|v2|v2-quality|v2-alt|v3|v3-router|v3-student|v3-tools|v3-tools-student|v4 [-Repeats N] [-Environment contoso-travel-NNNNNN]
  pwsh -File scripts/07-score.ps1 compare [-Environment contoso-travel-NNNNNN]

run      Scores one version on the 24 testing questions (default 3 repeats, so
         one noisy answer does not decide the result). Records each run in
         .azure/<environment>/scores/runs.jsonl. Billable.
compare  Prints three tables: each version (mean score, change vs v1, pass rate,
         easy/medium/hard, weakest area, speed, tokens), the climb (each version
         against the best version so far, with a 95% interval, the policy
         dimensions, the cost per answer, and whether it is the new best), and
         each scorecard dimension's average per version. Saves summary.md and
         the climb.svg chart under .azure/<environment>/scores/. Read-only.

Scoring runs in src/scripts/score-version.cs and the comparison in
src/scripts/compare-scores.cs.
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
if (-not $Phase) {
    Write-Host $usage
    exit 0
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    if ($Phase -cnotin 'run', 'compare') {
        Exit-Script 2 "Unknown phase $Phase."
    }
    if ($Phase -ceq 'run') {
        if (-not $Label) {
            Exit-Script 2 'Pass -Label v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, v3-tools-student, or v4.'
        }
        if ($Repeats -cnotmatch '\A[1-9][0-9]*\z') {
            Exit-Script 2 'Repeats must be a whole number of at least 1.'
        }
        Get-LabelKey $Label | Out-Null
    }

    $session = Use-Environment $Environment
    $stateRoot = $session.StateRoot -replace '\\', '/'

    if ($Phase -ceq 'compare') {
        Invoke-ContosoApp compare-scores | Out-Null
        exit $LASTEXITCODE
    }

    $version, $config = Get-ContosoQuery -Name config-info -Arguments @('label', $Label) -Query 'version,config'
    if (-not $version) {
        Exit-Script 9 "$Label has not been built yet in $($session.Name)."
    }
    if (-not (Test-Path -LiteralPath "src/agent/.agent_configs/$config/metadata.yaml" -PathType Leaf)) {
        Exit-Script 10 "Config folder .agent_configs/$config is missing."
    }

    # The Foundry Evals API pins the agent version; azd ai eval run start cannot. The app names the rounds, keeps a log
    # of each one in the scores folder, and records them in runs.jsonl.
    Invoke-ContosoApp score-version @('--label', $Label, '--version', $version, '--repeats', $Repeats) | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Exit-Script 11 "Scoring failed; read the round log in $stateRoot/scores/."
    }
    Write-Host 'Done. Compare versions with: pwsh -File scripts/07-score.ps1 compare'
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
