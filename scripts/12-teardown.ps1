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

Azure can take up to an hour to delete the resource group. Output from azd is
shown after it finishes. If only Foundry accounts/projects remain, the script
checks each account for model deployments and reports a limited success only
when azd succeeded or reported the recognized default-project deletion timeout.
Other errors, remaining deployments, and failed checks remain failures.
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
    Write-Host 'azd output will be displayed when it finishes.'
    $PSNativeCommandUseErrorActionPreference = $false
    $downOutput = @(azd down --force --purge --no-prompt 2>&1 | ForEach-Object { "$_" })
    $status = $LASTEXITCODE
    $downOutput | ForEach-Object { Write-Host $_ }
    $exists = [string](az group exists --name $resourceGroup --subscription $subscriptionId)
    if ($LASTEXITCODE -ne 0 -or $exists -cnotin @('true', 'false')) {
        Exit-Script 6 "Could not verify whether $resourceGroup exists (azd down exit code $status)."
    }
    if ($exists -ceq 'false') {
        if ($status -ne 0) {
            Exit-Script $status "azd down failed (exit code $status) after deleting $resourceGroup. Fix the error above, then run this script again."
        }
        Write-Host "Deleted and purged $resourceGroup."
        exit 0
    }

    $knownTimeout = $false
    $defaultProjectError = '"message": "{\"error\":{\"code\":\"CannotDeleteDefaultProject\",\"message\":\"Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.\"}}"'
    if ($status -ne 0 -and ($downOutput -match '^ERROR CODE: ResourceGroupDeletionTimeout$') -and
        ($downOutput | Where-Object { $_.Contains($defaultProjectError) }) -and
        @($downOutput -match '^ERROR:').Count -eq 1 -and @($downOutput -match '\(x\) Failed:').Count -eq 1) {
        $unexpected = @($downOutput | Where-Object {
            $_ -notmatch '^\s*$|^Deleting all resources and deployed code on Azure \(azd down\)$|^Local application code is not deleted when running .azd down.\.$|^Discovering resources to delete\.\.\.$|^Deleting your resources can take some time\.$|^Purging Log Analytics Workspace: |^\s*\(✓\) Done: Purging Log Analytics Workspace: |^Deleting resource group |^\s*\(x\) Failed: Failed deleting resource group |^ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: |^-+$|^RESPONSE 409: 409 Conflict$|^ERROR CODE: ResourceGroupDeletionTimeout$|^\s*[{}\[\],]+\s*$|^\s*"error": \{$|^\s*"code": "ResourceGroupDeletionTimeout",?$|^\s*"message": "Deletion of resource group .*|^\s*"details": \[$|^\s*"target": ".*/providers/Microsoft.CognitiveServices/accounts/.*",?$|^\s*"message": .*CannotDeleteDefaultProject|^TraceID: |^Deleting model deployment |^Foundry account .* has no model deployments; azd down deletes it with |^Foundry account .* is already deleted\.$|^No Foundry account .*nothing to delete first\.$' -or
            ($_ -match 'error|failed|failure|"code"' -and $_ -notmatch '^\s*\(x\) Failed: Failed deleting resource group |^ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: |^ERROR CODE: ResourceGroupDeletionTimeout\s*$|^\s*"error": \{|^\s*"code": "ResourceGroupDeletionTimeout",?\s*$|^\s*"message": .*CannotDeleteDefaultProject')
        })
        $knownTimeout = $unexpected.Count -eq 0
    }

    $remainingOutput = @(az resource list --resource-group $resourceGroup --subscription $subscriptionId --query '[].[type,id]' -o tsv)
    if ($LASTEXITCODE -ne 0) {
        Exit-Script 6 "Could not list resources in $resourceGroup (azd down exit code $status)."
    }
    [Console]::Error.WriteLine("$resourceGroup still exists (azd down exit code $status). Remaining resources:")
    $foundryOnly = $true
    $accounts = @()
    $projects = @()
    foreach ($line in $remainingOutput) {
        [Console]::Error.WriteLine("  $line")
        $parts = "$line".Split("`t")
        if ($parts.Count -ne 2 -or -not $parts[1]) { $foundryOnly = $false; continue }
        $prefix = "/subscriptions/$subscriptionId/resourceGroups/$resourceGroup/providers/Microsoft.CognitiveServices/accounts/"
        switch ($parts[0]) {
            'Microsoft.CognitiveServices/accounts' {
                if ($parts[1] -notmatch "^$([regex]::Escape($prefix))[^/]+$") { $foundryOnly = $false }
                $accounts += $parts[1]
            }
            'Microsoft.CognitiveServices/accounts/projects' {
                if ($parts[1] -notmatch "^$([regex]::Escape($prefix))[^/]+/projects/[^/]+$") { $foundryOnly = $false }
                $projects += $parts[1]
            }
            default { $foundryOnly = $false }
        }
    }
    if (-not $remainingOutput) { [Console]::Error.WriteLine('  (none listed; Azure may still be deleting the group)') }
    if (-not $accounts) { $foundryOnly = $false }
    foreach ($project in $projects) {
        $parent = $project -replace '(?i)/projects/[^/]+$', ''
        if ($accounts -notcontains $parent) { $foundryOnly = $false }
    }
    if ($foundryOnly) {
        foreach ($id in $accounts) {
            # az cognitiveservices account show has no --ids option; it needs the name and resource group.
            $account = $id.Split('/')[-1]
            $kind = [string](az cognitiveservices account show --name $account --resource-group $resourceGroup --subscription $subscriptionId --query kind -o tsv)
            if ($LASTEXITCODE -ne 0 -or $kind -cne 'AIServices') {
                Exit-Script 6 "Could not verify Foundry AIServices account $id."
            }
            $deployments = @(az cognitiveservices account deployment list --name $account --resource-group $resourceGroup --subscription $subscriptionId --query '[].name' -o tsv)
            if ($LASTEXITCODE -ne 0) { Exit-Script 6 "Could not verify model deployments for $id." }
            if ($deployments.Count -gt 0) { Exit-Script 6 "Model deployments remain in ${id}: $($deployments -join ', ')" }
        }
        if ($status -eq 0 -or $knownTimeout) {
            [Console]::Error.WriteLine("Limited success: only the Foundry accounts/projects above remain in $resourceGroup; no model deployments were listed.")
            [Console]::Error.WriteLine("The resource group and these resources still exist and may incur costs (including hosted-agent usage). Check Azure billing and retry cleanup later. azd exit code: $status.")
            exit 0
        }
    }
    [Console]::Error.WriteLine("Teardown is incomplete or azd reported another failure. Investigate the output above; retry cleanup for $resourceGroup.")
    exit 6
}
finally {
    Pop-Location
}
