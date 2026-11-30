#Requires -Version 7.6
<#
.SYNOPSIS
  Delete and purge a generated Contoso Travel session environment.
.DESCRIPTION
  The PowerShell twin of scripts/12-teardown.sh. Run it with: pwsh -File scripts/12-teardown.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Environment,
    [switch] $Yes,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Delete and purge a generated Contoso Travel session environment.

Usage: pwsh -File scripts/12-teardown.ps1 [-Environment contoso-travel-NNNNNN] [-Yes]

Runs azd down --force --purge for the selected azd environment, or the one
-Environment names. The script refuses environments outside
contoso-travel-NNNNNN and resource groups other than rg-<environment> in the
rg-contoso-travel-NNNNNN namespace. Unless you pass -Yes, it asks twice: the full
resource-group name, then an explicit y/N purge approval.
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
            Exit-Script 3 "Refusing environment ${Environment}: only contoso-travel-NNNNNN environments can be torn down."
        }
        azd env select $Environment --no-prompt | Out-Null
    }
    $environmentName = Get-AzdValue AZURE_ENV_NAME
    if (-not (Test-SessionEnvironment $environmentName)) {
        $shown = if ($environmentName) { $environmentName } else { '(none selected)' }
        Exit-Script 3 "Refusing environment ${shown}: only contoso-travel-NNNNNN environments can be torn down."
    }
    $resourceGroup = Get-AzdValue AZURE_RESOURCE_GROUP
    if (-not $resourceGroup) {
        # A first provision that failed early never recorded the group; main.bicep names it rg-<environment>.
        $resourceGroup = "rg-$environmentName"
    }
    if (-not (Test-SessionResourceGroup $resourceGroup) -or $resourceGroup -cne "rg-$environmentName") {
        Exit-Script 3 "Refusing to delete unsafe resource group: $resourceGroup"
    }
    $subscriptionId = Get-AzdValue AZURE_SUBSCRIPTION_ID
    if (-not $subscriptionId) {
        Exit-Script 3 "AZURE_SUBSCRIPTION_ID is not set in $environmentName."
    }
    $subscriptionName = [string](az account show --subscription $subscriptionId --query name -o tsv)
    Write-Host "Subscription:   $subscriptionName ($subscriptionId)"
    Write-Host "Environment:    $environmentName"
    Write-Host "Resource group: $resourceGroup"

    if (-not $Yes) {
        if ([Console]::IsInputRedirected) {
            Exit-Script 2 'Confirmation requires a terminal. Pass -Yes to delete without asking.'
        }
        $confirmation = Read-Host 'Type the full resource group name to confirm deletion'
        if ($confirmation -cne $resourceGroup) {
            Exit-Script 4 'Confirmation did not match; nothing deleted.'
        }
        $purgeConfirmation = Read-Host 'Permanently delete and purge this resource group? [y/N]'
        if ($purgeConfirmation -notmatch '\A[Yy]\z') {
            Exit-Script 5 'Purge was not approved; nothing deleted.'
        }
    }

    azd down --force --purge --no-prompt
    if ([string](az group exists --name $resourceGroup --subscription $subscriptionId) -eq 'true') {
        Exit-Script 6 "Resource group deletion was submitted but $resourceGroup still exists. Verify in Azure."
    }
    Write-Host "Deleted and purged $resourceGroup."
}
finally {
    Pop-Location
}
