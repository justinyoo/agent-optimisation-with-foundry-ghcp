#Requires -Version 7.6
<#
.SYNOPSIS
  Run read-only checks against the selected Contoso Travel session environment.
.DESCRIPTION
  The PowerShell twin of scripts/03-check.sh. Run it with: pwsh -File scripts/03-check.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Run read-only checks against the selected Contoso Travel session environment.

Usage: pwsh -File scripts/03-check.ps1 [-Verbose] [-Environment contoso-travel-NNNNNN]

Checks the environment and resource-group names, the five model deployments, the
Hosted Agent's live version, the portal's health and latest revision, the portal
identity's roles and the registry it pulls from, and the roles Agent Insights
needs. It also shows the Application Insights trace counts of the last 24 hours,
which never fail the check. It creates, updates, and deletes nothing. By default
it prints the failed checks, warnings, and READY or NOT READY; -Verbose also
shows the passing checks, their details, and the trace counts. -Environment
selects that azd environment first. The checks live in
src/scripts/check-deployment.cs, which the azd postup hook also runs (without the
trace counts).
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
    if ($Environment) {
        if (-not (Test-SessionEnvironment $Environment)) {
            Exit-Script 2 'Environment must match contoso-travel-NNNNNN.'
        }
        # azd reports a missing environment on stdout, so say it here.
        $PSNativeCommandUseErrorActionPreference = $false
        azd env select $Environment --no-prompt *> $null
        if ($LASTEXITCODE -ne 0) {
            Exit-Script 2 "azd environment $Environment does not exist here. Create it with: pwsh -File scripts/02-setup.ps1"
        }
        $PSNativeCommandUseErrorActionPreference = $true
    }
    $arguments = @()
    if ([bool]$PSBoundParameters['Verbose']) {
        $arguments += '--verbose'
    }
    Invoke-ContosoApp check-deployment $arguments | Out-Null
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
