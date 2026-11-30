#Requires -Version 7.6
<#
.SYNOPSIS
  azd predown hook (azure.yaml). Deletes the model deployments of every Cognitive Services (Foundry) account in the
  resource group before azd down deletes the group.
.DESCRIPTION
  Runs before every azd down, without prompts. Azure does not delete an account that still has model deployments
  (CannotDeleteAccountWithDeployments), not even with its resource group; azd's own Foundry provider deletes them
  first for the same reason. azd down then deletes the resource group, and --purge purges what Azure soft-deleted. An
  account and its default project can only go together (CannotDeleteDefaultProject), which Azure currently refuses;
  scripts/12-teardown then reports what is left (see infra/README.md, Teardown). Running the hook again is safe: a
  missing account or group leaves nothing to delete. The hook never calls scripts/ and works from any directory.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$environmentName = [string]$env:AZURE_ENV_NAME
if ($environmentName -cnotmatch '\Acontoso-travel-[0-9]{6}\z') {
    [Console]::Error.WriteLine("Refusing to tear down azd environment `"$environmentName`": session environments are named contoso-travel-NNNNNN.")
    exit 3
}
$resourceGroup = if ($env:AZURE_RESOURCE_GROUP) { [string]$env:AZURE_RESOURCE_GROUP } else { "rg-$environmentName" }
if ($resourceGroup -cne "rg-$environmentName") {
    [Console]::Error.WriteLine("Refusing to delete model deployments in ${resourceGroup}: $environmentName uses rg-$environmentName.")
    exit 3
}
$subscriptionId = [string]$env:AZURE_SUBSCRIPTION_ID
if (-not $subscriptionId) {
    [Console]::Error.WriteLine("AZURE_SUBSCRIPTION_ID must be set in $environmentName.")
    exit 2
}

# Runs az and returns its exit code, its output lines, and its whole output for messages.
function Invoke-Az {
    $output = @(az @args --subscription $subscriptionId --only-show-errors 2>&1 | ForEach-Object { "$_" })
    [pscustomobject]@{
        Status  = $LASTEXITCODE
        Lines   = @($output | Where-Object { $_ })
        Text    = $output -join "`n"
        Missing = ($output -join "`n") -match '\((ResourceNotFound|ResourceGroupNotFound)\)'
    }
}

# Stops the hook with az's message and exit code.
function Stop-Hook {
    param([Parameter(Mandatory)] [object] $Result, [Parameter(Mandatory)] [string] $Message)
    [Console]::Error.WriteLine($Result.Text)
    [Console]::Error.WriteLine("$Message Fix the error above, then run azd down again.")
    exit $Result.Status
}

$list = Invoke-Az cognitiveservices account list --resource-group $resourceGroup --query '[].name' -o tsv
if ($list.Status -ne 0 -and -not $list.Missing) {
    Stop-Hook $list "Could not list the Foundry accounts in $resourceGroup."
}
$accounts = if ($list.Status -eq 0) { $list.Lines } else { @() }
if (-not $accounts) {
    Write-Host "No Foundry account in $resourceGroup; nothing to delete first."
    exit 0
}

foreach ($account in $accounts) {
    $deployments = Invoke-Az cognitiveservices account deployment list --name $account --resource-group $resourceGroup --query '[].name' -o tsv
    if ($deployments.Status -ne 0) {
        if (-not $deployments.Missing) {
            Stop-Hook $deployments "Could not list the model deployments of $account."
        }
        Write-Host "Foundry account $account is already deleted."
        continue
    }
    foreach ($deployment in $deployments.Lines) {
        Write-Host "Deleting model deployment $deployment of $account..."
        $delete = Invoke-Az cognitiveservices account deployment delete --name $account --resource-group $resourceGroup --deployment-name $deployment
        if ($delete.Status -ne 0) {
            Stop-Hook $delete "Could not delete model deployment $deployment of $account."
        }
    }
    Write-Host "Foundry account $account has no model deployments; azd down deletes it with $resourceGroup."
}
