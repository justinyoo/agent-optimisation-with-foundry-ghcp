#Requires -Version 7.6
<#
.SYNOPSIS
  Run read-only Contoso Travel Azure and toolchain readiness checks.
.DESCRIPTION
  The PowerShell twin of scripts/preflight.sh. Run it with: pwsh -File scripts/preflight.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Subscription = $env:CONTOSO_SUBSCRIPTION,
    [string] $Location = $env:CONTOSO_LOCATION,
    [string] $Output,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Run read-only Contoso Travel Azure and toolchain readiness checks.

Usage: pwsh -File scripts/preflight.ps1 [-Subscription NAME_OR_ID] [-Location REGION] [-Output FILE] [-Verbose]

Set CONTOSO_SUBSCRIPTION and CONTOSO_LOCATION, or pass -Subscription and
-Location; parameters override the variables.

The command creates no Azure resources and does not change the Azure CLI's
default subscription. It checks the toolchain, both sign-ins, the subscription,
and the region's model catalog and quota for the five model deployments, and
records optional advanced capability findings separately. A subscription that
runs on credits must build the images locally (remoteBuild: false in
azure.yaml), because ACR Tasks don't run on free credits. It exits 5 when a core
model is unavailable or the images can't build remotely. By default it prints
only READY or NOT READY; -Verbose prints the redacted report, and -Output FILE
saves the full report, including subscription and principal IDs. The checks live
in src/scripts/preflight.cs, which the azd preprovision hook also runs.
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
if ($Output) {
    # _common.ps1 moves to the repository root; keep a relative path relative to where the command ran.
    $Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    if (-not $Subscription -or -not $Location) {
        Exit-Script 2 'Set CONTOSO_SUBSCRIPTION and CONTOSO_LOCATION, or pass -Subscription and -Location.'
    }
    $arguments = @('--subscription', $Subscription, '--location', $Location)
    if ($Output) {
        $arguments += @('--output', $Output)
    }
    if ([bool]$PSBoundParameters['Verbose']) {
        $arguments += '--verbose'
    }
    Invoke-ContosoApp preflight $arguments | Out-Null
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
