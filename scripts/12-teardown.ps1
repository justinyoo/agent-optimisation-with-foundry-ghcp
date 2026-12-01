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
-Environment names. azd first runs the predown hook (infra/hooks/predown.ps1),
which deletes the Foundry model deployments: Azure does not delete an account
that still has any. The script refuses environments outside
contoso-travel-NNNNNN and resource groups other than rg-<environment> in the
rg-contoso-travel-NNNNNN namespace. Unless you pass -Yes, it asks twice: the
full resource-group name, then an explicit y/N purge approval.

Azure can take up to an hour to delete the resource group. If the group is
still there afterwards, the script lists what is left, keeps the local azd
environment, and exits 6; run it again later. Azure currently refuses to
delete a Foundry account with its default project (CannotDeleteDefaultProject),
which leaves the account and its project behind (see infra/README.md).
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
        # azd reports a missing environment on stdout, so say it here.
        $PSNativeCommandUseErrorActionPreference = $false
        azd env select $Environment --no-prompt *> $null
        if ($LASTEXITCODE -ne 0) {
            Exit-Script 3 "azd environment $Environment does not exist here; nothing deleted."
        }
        $PSNativeCommandUseErrorActionPreference = $true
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

    Write-Host "Azure can take up to an hour to delete $resourceGroup."
    $PSNativeCommandUseErrorActionPreference = $false
    azd down --force --purge --no-prompt
    $status = $LASTEXITCODE
    $exists = [string](az group exists --name $resourceGroup --subscription $subscriptionId) -eq 'true'
    if (-not $exists) {
        if ($status -ne 0) {
            Exit-Script $status "azd down failed (exit code $status) after deleting $resourceGroup. Fix the error above, then run this script again."
        }
        Write-Host "Deleted and purged $resourceGroup."
        exit 0
    }

    # The group survived: list what is left and explain the known platform issue.
    $remaining = @(az resource list --resource-group $resourceGroup --subscription $subscriptionId --query '[].type' -o tsv 2>$null |
            ForEach-Object { "$_".Trim() } | Where-Object { $_ })
    [Console]::Error.WriteLine("$resourceGroup is not fully torn down (azd down exit code $status). Remaining resources:")
    foreach ($type in $remaining) {
        [Console]::Error.WriteLine("  $type")
    }
    if (-not $remaining) {
        [Console]::Error.WriteLine('  (none listed; Azure may still be deleting the group)')
    }
    $foundryTypes = @('Microsoft.CognitiveServices/accounts', 'Microsoft.CognitiveServices/accounts/projects')
    if ($remaining -and -not ($remaining | Where-Object { $foundryTypes -notcontains $_ })) {
        [Console]::Error.WriteLine('Azure is refusing to delete the Foundry account with its default project (CannotDeleteDefaultProject). This is an Azure platform issue outside this repository.')
        [Console]::Error.WriteLine('The remaining account has no model deployments and incurs no charge.')
        [Console]::Error.WriteLine("Run this script again later, or delete $resourceGroup in the Azure portal once Azure resolves it.")
        [Console]::Error.WriteLine("The local azd environment $environmentName is kept so that the rerun works.")
    }
    else {
        [Console]::Error.WriteLine("Fix the problem above, then run this script again. The local azd environment $environmentName is kept.")
    }
    exit 6
}
finally {
    Pop-Location
}
