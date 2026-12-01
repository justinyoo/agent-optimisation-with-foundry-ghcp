#Requires -Version 7.6
<#
.SYNOPSIS
  Register the locked scorecard and let Rubric Evaluator draft one from v1's traces.
.DESCRIPTION
  The PowerShell twin of scripts/06-scorecard.sh. Run it with: pwsh -File scripts/06-scorecard.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch] $Check,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Register the locked scorecard and let Rubric Evaluator draft one from v1's traces.

Usage: pwsh -File scripts/06-scorecard.ps1 [-Check] [-Environment contoso-travel-NNNNNN]

Uploads the exploring and testing question sets and registers data/scorecard.json
as contoso-travel-scorecard: the reviewed, locked scorecard that step 07 scores
every version with, the same in every environment. Then asks Foundry to draft
contoso-travel-scorecard-draft from four inputs: v1's exploring traces (step 04),
the v1 agent itself, the exploring questions, and our guidance plus the Insights
findings (step 05), and shows how the draft compares with the locked scorecard.
Without a v1 exploring run it skips the draft. Existing evaluators are reused,
never replaced. -Check runs the local checks only. The work is done by
src/scripts/build-scorecard.cs.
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
    $session = Use-Environment $Environment
    $stateRoot = $session.StateRoot -replace '\\', '/'
    $arguments = @('--project-endpoint', $session.ProjectEndpoint)
    if (-not $Check) {
        if (-not (Test-Path -LiteralPath "$stateRoot/questions/exploring-v1-latest.json" -PathType Leaf)) {
            Write-Host 'No v1 exploring run yet: registering the locked scorecard only. Run scripts/04-run-questions.ps1, then this step again, to see the draft.'
        }
        elseif (-not (Test-Path -LiteralPath "$stateRoot/insights/findings.json" -PathType Leaf)) {
            Write-Host 'No saved Insights findings; drafting from traces and guidance only.'
        }
        $arguments = @('--apply') + $arguments
    }
    Invoke-ContosoApp build-scorecard $arguments | Out-Null
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    if ($Check) {
        Write-Host 'Build the scorecard with: pwsh -File scripts/06-scorecard.ps1'
    }
    elseif (Test-Path -LiteralPath "$stateRoot/questions/exploring-v1-latest.json" -PathType Leaf) {
        Write-Host "Both scorecards are saved under $stateRoot/scorecard/. Read the draft next to data/scorecard.json before scoring."
    }
    else {
        Write-Host "The locked scorecard is saved under $stateRoot/scorecard/. Score v1 with: pwsh -File scripts/07-score.ps1 run -Label v1"
    }
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
