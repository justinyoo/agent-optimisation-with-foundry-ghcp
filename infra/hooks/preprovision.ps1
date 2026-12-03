#Requires -Version 7.6
<#
.SYNOPSIS
  azd preprovision hook (azure.yaml). Runs before every azd provision and azd up, without prompts.
.DESCRIPTION
  1. Refuses azd environments that setup did not generate: main.bicep names the resource group rg-<environment>, so
     contoso-travel-NNNNNN keeps provisioning inside rg-contoso-travel-NNNNNN.
  2. Checks the region's model catalog and quota, and that a subscription that runs on credits builds the images
     locally, with src/scripts/preflight.cs, and keeps the full report in .azure/<environment>/preflight.json.
  3. Records CONTOSO_CONFIGURATION (baseline when unset) and its CONTOSO_INSTRUCTION_SHA from
     src/scripts/config-info.cs; the portal settings (main.parameters.json) and the agent (azure.yaml) read both.
     Records CONTOSO_TOOLSET 1 (the original tools) when unset; the agent reads it too.
  azd reloads the environment after the hook, so this provision already uses the recorded values. The hook never
  calls scripts/ and finds the repository from its own location, whatever the working directory.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$env:DOTNET_NOLOGO = '1'

# Runs src/scripts/<Name>.cs and returns its stdout. Without -AllowFailure a nonzero exit code stops the hook.
function Invoke-App {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [string[]] $Arguments = @(),
        [switch] $AllowFailure
    )
    $PSNativeCommandUseErrorActionPreference = -not $AllowFailure
    dotnet run --file (Join-Path $repoRoot "src/scripts/$Name.cs") -- @Arguments
}

$environmentName = [string]$env:AZURE_ENV_NAME
if ($environmentName -cnotmatch '\Acontoso-travel-[0-9]{6}\z') {
    [Console]::Error.WriteLine("Refusing to provision azd environment `"$environmentName`": session environments are named contoso-travel-NNNNNN.")
    [Console]::Error.WriteLine('Create one with: pwsh -File scripts/02-setup.ps1')
    exit 3
}
if (-not $env:AZURE_SUBSCRIPTION_ID -or -not $env:AZURE_LOCATION) {
    [Console]::Error.WriteLine("Set the subscription and region of $environmentName first:")
    [Console]::Error.WriteLine('  azd env set AZURE_SUBSCRIPTION_ID <subscription-id>')
    [Console]::Error.WriteLine('  azd env set AZURE_LOCATION eastus2')
    exit 2
}

$report = Join-Path $repoRoot ".azure/$environmentName/preflight.json"
Invoke-App preflight @('--subscription', $env:AZURE_SUBSCRIPTION_ID, '--location', $env:AZURE_LOCATION, '--output', $report) -AllowFailure | Out-Null
$status = $LASTEXITCODE
if ($status -ne 0) {
    [Console]::Error.WriteLine("Preflight stopped provisioning (exit code $status). Fix the problems above or choose another region, then provision again.")
    exit $status
}

$configuration = [string]$env:CONTOSO_CONFIGURATION
if (-not $configuration) {
    $configuration = 'baseline'
    azd env set CONTOSO_CONFIGURATION $configuration --environment $environmentName | Out-Null
}
$instructionSha = [string](Invoke-App config-info @('config', $configuration, '--query', 'instruction_sha'))
if (-not $instructionSha) {
    [Console]::Error.WriteLine("CONTOSO_CONFIGURATION names $configuration, but src/agent/.agent_configs/$configuration does not exist.")
    exit 6
}
azd env set CONTOSO_INSTRUCTION_SHA $instructionSha --environment $environmentName | Out-Null
Write-Host "Configuration $configuration has instruction SHA $($instructionSha.Substring(0, [Math]::Min(12, $instructionSha.Length)))."
if (-not $env:CONTOSO_TOOLSET) {
    azd env set CONTOSO_TOOLSET 1 --environment $environmentName | Out-Null
    Write-Host 'v1 starts with toolset 1, the original tools.'
}
