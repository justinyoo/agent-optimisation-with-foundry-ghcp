#Requires -Version 7.6
<#
.SYNOPSIS
  Turn v1's traces into a scorecard that defines a good answer.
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
Turn v1's traces into a scorecard that defines a good answer.

Usage: pwsh -File scripts/06-scorecard.ps1 [-Check] [-Environment contoso-travel-NNNNNN]

Uploads the exploring and testing question sets, then asks Foundry to draft the
contoso-travel-scorecard from four inputs: v1's exploring traces (step 04), the
v1 agent itself, the exploring questions, and our guidance plus the Insights
findings (step 05). An existing scorecard is reused, never replaced, so every
version is graded the same way. -Check runs the local checks only. The work is
done by src/scripts/build-scorecard.cs.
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
            Exit-Script 9 'Run scripts/04-run-questions.ps1 first; the scorecard is built from those traces.'
        }
        if (-not (Test-Path -LiteralPath "$stateRoot/insights/findings.json" -PathType Leaf)) {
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
    else {
        Write-Host "Open the draft under $stateRoot/scorecard/ and read it before scoring anything."
    }
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
