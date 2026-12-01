#Requires -Version 7.6
<#
.SYNOPSIS
  azd postdeploy hook of the contoso-travel service (azure.yaml). Records v1 once and gives the hosted agent's
  identity Monitoring Reader on Application Insights.
.DESCRIPTION
  Runs after every deploy of the hosted agent (azd up, azd deploy contoso-travel, and the session steps that build
  new versions), without prompts:
  1. When no v1 is recorded yet, records the deployed version as label v1: CONTOSO_VERSION_V1, CONTOSO_MODEL_V1 (the
     model of its configuration), CONTOSO_CONFIG_V1 (CONTOSO_CONFIGURATION, baseline when unset), and
     CONTOSO_TOOLSET_V1 (CONTOSO_TOOLSET, 1 when unset). Later deploys
     never change v1.
  2. Gives the hosted agent's identity Monitoring Reader on Application Insights, by role name, so Agent Insights can
     correlate the agent's monitoring evidence. The identity exists only after the first deploy, which is why a hook
     assigns it instead of Bicep. Assigning a role the identity already has succeeds.
  Rerun it without a new agent version: azd hooks run postdeploy --service contoso-travel
  The hook never calls scripts/ and finds the repository from its own location (azd runs it in src/agent).
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_NOLOGO = '1'

# Runs src/scripts/<Name>.cs and returns its stdout; a nonzero exit code stops the hook.
function Invoke-App {
    param([Parameter(Mandatory)] [string] $Name, [string[]] $Arguments = @())
    dotnet run --file (Join-Path $repoRoot "src/scripts/$Name.cs") -- @Arguments
}

$environmentName = [string]$env:AZURE_ENV_NAME
$subscriptionId = [string]$env:AZURE_SUBSCRIPTION_ID
$insightsId = [string]$env:AZURE_APPLICATION_INSIGHTS_RESOURCE_ID
if (-not $environmentName -or -not $subscriptionId -or -not $insightsId) {
    [Console]::Error.WriteLine('AZURE_ENV_NAME, AZURE_SUBSCRIPTION_ID, and AZURE_APPLICATION_INSIGHTS_RESOURCE_ID must be set. Provision first: azd provision')
    exit 2
}
$insightsName = $insightsId.Split('/')[-1]

$v1Version = [string](Invoke-App config-info @('label', 'v1', '--query', 'version'))
$principalId = [string]$env:AGENT_CONTOSO_TRAVEL_INSTANCE_IDENTITY_PRINCIPAL_ID
$latestVersion = ''
if (-not $v1Version -or -not $principalId) {
    $agentStatus = @(Invoke-App agent-status @('--query', 'latest_version,instance_principal_id'))
    $latestVersion = [string]$agentStatus[0]
    if (-not $principalId -and $agentStatus.Count -gt 1) {
        $principalId = [string]$agentStatus[1]
    }
}

if ($v1Version) {
    Write-Host "v1 stays contoso-travel version $v1Version."
}
else {
    if (-not $latestVersion) {
        [Console]::Error.WriteLine('contoso-travel has no version to record as v1. Deploy it again: azd deploy contoso-travel')
        exit 1
    }
    $configuration = if ($env:CONTOSO_CONFIGURATION) { [string]$env:CONTOSO_CONFIGURATION } else { 'baseline' }
    $toolset = if ($env:CONTOSO_TOOLSET) { [string]$env:CONTOSO_TOOLSET } else { '1' }
    $model = [string](Invoke-App config-info @('config', $configuration, '--query', 'model'))
    if (-not $model) {
        $model = [string]$env:AZURE_AI_MODEL_DEPLOYMENT_NAME
    }
    azd env set CONTOSO_VERSION_V1 $latestVersion --environment $environmentName | Out-Null
    azd env set CONTOSO_MODEL_V1 $model --environment $environmentName | Out-Null
    azd env set CONTOSO_CONFIG_V1 $configuration --environment $environmentName | Out-Null
    azd env set CONTOSO_TOOLSET_V1 $toolset --environment $environmentName | Out-Null
    Write-Host "Recorded v1 as contoso-travel version $latestVersion ($model, config $configuration, toolset $toolset)."
}

if (-not $principalId) {
    [Console]::Error.WriteLine('contoso-travel reports no instance identity, so it cannot get Monitoring Reader. Check it with: azd ai agent show')
    exit 1
}
$PSNativeCommandUseErrorActionPreference = $false
$output = az role assignment create --role 'Monitoring Reader' `
    --assignee-object-id $principalId --assignee-principal-type ServicePrincipal `
    --scope $insightsId --subscription $subscriptionId --only-show-errors -o none 2>&1
$status = $LASTEXITCODE
$PSNativeCommandUseErrorActionPreference = $true
$text = (@($output) | ForEach-Object { "$_" }) -join "`n"
if ($status -eq 0) {
    Write-Host "The hosted agent identity has Monitoring Reader on $insightsName."
}
elseif ($text -match 'RoleAssignmentExists|already exists') {
    Write-Host "The hosted agent identity already has Monitoring Reader on $insightsName."
}
else {
    [Console]::Error.WriteLine($text)
    [Console]::Error.WriteLine("Could not give the hosted agent identity Monitoring Reader on $insightsName. Fix the error above, then run: azd hooks run postdeploy --service contoso-travel")
    exit $status
}
