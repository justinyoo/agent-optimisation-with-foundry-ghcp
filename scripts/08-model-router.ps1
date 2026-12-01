#Requires -Version 7.6
<#
.SYNOPSIS
  Build v2: the same agent and instructions, but Model Router picks the model.
.DESCRIPTION
  The PowerShell twin of scripts/08-model-router.sh. Run it with: pwsh -File scripts/08-model-router.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Mode = 'balanced',
    [switch] $Activate,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Build v2: the same agent and instructions, but Model Router picks the model.

Usage: pwsh -File scripts/08-model-router.ps1 [-Mode balanced|quality] [-Activate] [-Environment contoso-travel-NNNNNN]

-Mode balanced (default) builds v2 on the model-router deployment that
pwsh -File scripts/02-setup.ps1 created (Balanced routing: cheapest model within
a small quality band).

-Mode quality builds v2-quality: it creates or reuses a second deployment,
model-router-quality, whose routing mode is Quality (strongest model for each
prompt, regardless of cost), then creates one agent version that uses it.

Each mode creates one new agent version and smoke-tests it. The portal keeps
using whatever version it used before unless you pass -Activate. Running it
again reuses the recorded version.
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
    switch -CaseSensitive ($Mode) {
        'balanced' { $label = 'v2'; $deployment = 'model-router' }
        'quality' { $label = 'v2-quality'; $deployment = 'model-router-quality' }
        default { Exit-Script 2 "Unknown mode $Mode. Use balanced or quality." }
    }

    $session = Use-Environment $Environment
    $stateRoot = $session.StateRoot -replace '\\', '/'
    if (-not (Get-VersionFor v1)) {
        Exit-Script 9 'v1 is not recorded. Run pwsh -File scripts/02-setup.ps1 first.'
    }

    $version = Get-VersionFor $label
    if ($version) {
        Write-Host "Reusing $label (contoso-travel version $version)."
    }
    else {
        if ($Mode -ceq 'quality') {
            # Model Router's routing mode belongs to its deployment, so Quality routing needs a second deployment.
            $account = Get-AzdValue AZURE_AI_ACCOUNT_NAME
            if (-not $account) {
                Exit-Script 3 "AZURE_AI_ACCOUNT_NAME is not set in $($session.Name)."
            }
            $url = "https://management.azure.com/subscriptions/$($session.SubscriptionId)/resourceGroups/$($session.ResourceGroup)/providers/Microsoft.CognitiveServices/accounts/$account/deployments/${deployment}?api-version=2026-07-01"
            $PSNativeCommandUseErrorActionPreference = $false
            $state = [string](az rest --method get --url $url --query 'properties.routing.mode' -o tsv 2>$null)
            $PSNativeCommandUseErrorActionPreference = $true
            # A deployment that does not exist yet prints nothing, and [string] of no output is $null, not '', so compare
            # with -ieq instead of calling a method on it.
            if ($state -ieq 'quality') {
                Write-Host "Reusing $deployment (routing mode: quality)."
            }
            else {
                Write-Host "Creating $deployment with routing mode quality..."
                # The body goes in a file: az.cmd on Windows mangles JSON passed as an argument.
                $bodyFile = "$stateRoot/$deployment.json"
                $body = @'
{
  "sku": {"name": "GlobalStandard", "capacity": 300},
  "properties": {
    "model": {"format": "OpenAI", "name": "model-router", "version": "2025-11-18"},
    "routing": {"mode": "quality"}
  }
}
'@
                Set-Content -LiteralPath $bodyFile -Value (($body -replace "`r`n", "`n") + "`n") -NoNewline -Encoding utf8NoBOM
                az rest --method put --url $url -o none --body "@$bodyFile"
                Write-Host 'Created. Routing mode changes can take up to 5 minutes to take effect.'
            }
        }
        $previousLive = Get-LiveVersion
        # One change from v1: the model. The instructions and the toolset stay v1's.
        $toolset = Get-ToolsetFor v1
        $version = Invoke-DeployNewVersion -Model $deployment -Config $deployment -Toolset $toolset
        Set-RememberedVersion -Label $label -Version $version -Model $deployment -Config $deployment -Toolset $toolset
        if (-not $Activate) {
            Invoke-GoLive $previousLive
        }
    }

    if ($Activate) {
        Invoke-GoLive $version
    }
    Invoke-SmokeTest $version
    Write-Host "Next: pwsh -File scripts/07-score.ps1 run -Label $label"
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
