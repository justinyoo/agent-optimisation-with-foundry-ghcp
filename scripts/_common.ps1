#Requires -Version 7.6
<#
.SYNOPSIS
  Shared setup for the numbered session scripts. Dot-source this file; do not run it.
.DESCRIPTION
  The PowerShell twin of scripts/_common.sh, with the same helpers:

    _common.sh                  _common.ps1
    fail                        Exit-Script
    contoso_app                 Invoke-ContosoApp (and Get-ContosoQuery for --query values)
    env_value                   Get-AzdValue
    is_session_environment      Test-SessionEnvironment
    is_session_resource_group   Test-SessionResourceGroup
    use_environment             Use-Environment (returns Name, ResourceGroup, SubscriptionId, ProjectEndpoint, StateRoot)
    label_key                   Get-LabelKey
    version_for                 Get-VersionFor
    toolset_for                 Get-ToolsetFor
    remember_version            Set-RememberedVersion
    live_version                Get-LiveVersion
    go_live                     Invoke-GoLive
    deploy_new_version          Invoke-DeployNewVersion (returns the new version)
    smoke_test                  Invoke-SmokeTest

  Each version label (see scripts/_common.sh) maps to an immutable Hosted Agent version stored in the azd environment
  as CONTOSO_VERSION_<LABEL>, with CONTOSO_MODEL_<LABEL>, CONTOSO_CONFIG_<LABEL>, and CONTOSO_TOOLSET_<LABEL>
  alongside. The logic lives in the .NET file-based apps under src/scripts; these helpers only call them in order.

  Dot-sourcing moves to the repository root with Push-Location; every script calls Pop-Location in a finally block.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $RepoRoot
$env:AZURE_DEV_USER_AGENT = 'microsoft_foundry_skill'
# The apps' stdout carries their results, so keep the SDK's first-run banner out of it.
$env:DOTNET_NOLOGO = '1'
$SmokePrompt = 'For employee EMP-001, state the applicable booking lead-time policy and cite the rule ID. Do not prepare or submit an itinerary.'

# Writes the message to stderr and ends the script with the status.
function Exit-Script {
    param([Parameter(Mandatory)] [int] $Status, [Parameter(Mandatory)] [string] $Message)
    [Console]::Error.WriteLine($Message)
    exit $Status
}

# Runs src/scripts/<Name>.cs and returns its stdout: one JSON line, or with --query the named fields one per line. The
# app explains itself on stderr. A nonzero exit code does not throw; check $LASTEXITCODE.
function Invoke-ContosoApp {
    param([Parameter(Mandatory)] [string] $Name, [string[]] $Arguments = @())
    $PSNativeCommandUseErrorActionPreference = $false
    dotnet run --file (Join-Path $RepoRoot "src/scripts/$Name.cs") -- @Arguments
}

# Runs an app with --query and returns the fields' lines; a failing app ends the script with its exit code.
function Get-ContosoQuery {
    param([Parameter(Mandatory)] [string] $Name, [string[]] $Arguments = @(), [Parameter(Mandatory)] [string] $Query)
    $lines = Invoke-ContosoApp -Name $Name -Arguments ($Arguments + @('--query', $Query))
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    $lines
}

# Returns an azd environment value, or an empty string when it is not set. azd prints "key not found" on stdout, so
# the output counts only when the lookup succeeds. -Environment reads that environment instead of the selected one.
function Get-AzdValue {
    param([Parameter(Mandatory)] [string] $Name, [string] $Environment)
    $PSNativeCommandUseErrorActionPreference = $false
    $arguments = @('env', 'get-value', $Name, '--no-prompt')
    if ($Environment) {
        $arguments += @('--environment', $Environment)
    }
    $value = azd @arguments 2>$null
    if ($LASTEXITCODE -ne 0) {
        return ''
    }
    @($value) -join "`n"
}

# Setup generates contoso-travel-NNNNNN environments, and main.bicep names their resource groups rg-<environment>.
# Every other name is refused.
function Test-SessionEnvironment {
    param([string] $Name)
    $Name -cmatch '\Acontoso-travel-[0-9]{6}\z'
}

function Test-SessionResourceGroup {
    param([string] $Name)
    $Name -cmatch '\Arg-contoso-travel-[0-9]{6}\z'
}

# Selects the session environment and stops early if anything looks unsafe.
function Use-Environment {
    param([string] $Name)
    foreach ($command in 'az', 'azd', 'dotnet') {
        if (-not (Get-Command $command -CommandType Application -ErrorAction SilentlyContinue)) {
            Exit-Script 4 "Missing command $command. Install it, or rebuild the dev container."
        }
    }
    $PSNativeCommandUseErrorActionPreference = $false
    az account show --only-show-errors *> $null
    if ($LASTEXITCODE -ne 0) {
        Exit-Script 4 'Sign in first: az login --use-device-code'
    }
    azd auth login --check-status --no-prompt *> $null
    if ($LASTEXITCODE -ne 0) {
        Exit-Script 4 'Sign in first: azd auth login'
    }
    if ($Name) {
        if (-not (Test-SessionEnvironment $Name)) {
            Exit-Script 3 'Environment must match contoso-travel-NNNNNN.'
        }
        azd env select $Name --no-prompt *> $null
        if ($LASTEXITCODE -ne 0) {
            Exit-Script 3 "azd environment $Name does not exist here. Create it with: pwsh -File scripts/02-setup.ps1"
        }
    }
    $environmentName = Get-AzdValue AZURE_ENV_NAME
    if (-not (Test-SessionEnvironment $environmentName)) {
        $shown = if ($environmentName) { $environmentName } else { 'none' }
        Exit-Script 3 "The selected azd environment ($shown) is not a session environment. Run pwsh -File scripts/02-setup.ps1 or pass -Environment contoso-travel-NNNNNN."
    }
    $resourceGroup = Get-AzdValue AZURE_RESOURCE_GROUP
    if (-not (Test-SessionResourceGroup $resourceGroup)) {
        $shown = if ($resourceGroup) { $resourceGroup } else { '(not provisioned yet)' }
        Exit-Script 8 "Resource group $shown is not a generated rg-contoso-travel-NNNNNN group."
    }
    $subscriptionId = Get-AzdValue AZURE_SUBSCRIPTION_ID
    if (-not $subscriptionId) {
        Exit-Script 3 "AZURE_SUBSCRIPTION_ID is not set in $environmentName."
    }
    az account set --subscription $subscriptionId | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Exit-Script 4 "Cannot select subscription $subscriptionId. Sign in with an account that can use it: az login --use-device-code"
    }
    $stateRoot = Join-Path '.azure' $environmentName
    New-Item -ItemType Directory -Force -Path $stateRoot | Out-Null
    [pscustomobject]@{
        Name            = $environmentName
        ResourceGroup   = $resourceGroup
        SubscriptionId  = $subscriptionId
        ProjectEndpoint = Get-AzdValue FOUNDRY_PROJECT_ENDPOINT
        StateRoot       = $stateRoot
    }
}

# The environment-value key of a label (v3-tools is V3_TOOLS); unknown labels end the script with exit code 2.
function Get-LabelKey {
    param([Parameter(Mandatory)] [string] $Label)
    [string](Get-ContosoQuery -Name config-info -Arguments @('label', $Label) -Query key)
}

# The agent version recorded for a label, or an empty string if it is not built yet.
function Get-VersionFor {
    param([Parameter(Mandatory)] [string] $Label)
    [string](Get-ContosoQuery -Name config-info -Arguments @('label', $Label) -Query version)
}

function Set-RememberedVersion {
    [CmdletBinding(SupportsShouldProcess)]
    param(
        [Parameter(Mandatory)] [string] $Label,
        [Parameter(Mandatory)] [string] $Version,
        [Parameter(Mandatory)] [string] $Model,
        [Parameter(Mandatory)] [string] $Config,
        [Parameter(Mandatory)] [ValidateSet('1', '2')] [string] $Toolset
    )
    $key = Get-LabelKey $Label
    if ($PSCmdlet.ShouldProcess("CONTOSO_*_$key", "Record $Label as contoso-travel version $Version")) {
        azd env set "CONTOSO_VERSION_$key" $Version | Out-Null
        azd env set "CONTOSO_MODEL_$key" $Model | Out-Null
        azd env set "CONTOSO_CONFIG_$key" $Config | Out-Null
        azd env set "CONTOSO_TOOLSET_$key" $Toolset | Out-Null
        Write-Host "Recorded $Label as contoso-travel version $Version ($Model, config $Config, toolset $Toolset)."
    }
}

# The toolset (1 or 2) a label was built with; 1 for a label that recorded none.
function Get-ToolsetFor {
    param([Parameter(Mandatory)] [string] $Label)
    $value = [string](Get-ContosoQuery -Name config-info -Arguments @('label', $Label) -Query toolset)
    if ($value) { $value } else { '1' }
}

# The version currently answering the portal and the default endpoint.
function Get-LiveVersion {
    $value = [string](Get-ContosoQuery -Name agent-status -Query live_version)
    if ($value -cnotmatch '\A[0-9]+\z') {
        $value = Get-VersionFor v1
    }
    $value
}

function Invoke-GoLive {
    param([Parameter(Mandatory)] [string] $Version)
    Invoke-ContosoApp -Name switch-agent-version -Arguments @('--version', $Version, '--apply') | Out-Null
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    Write-Host "The portal now uses contoso-travel version $Version."
}

# Deploys one new immutable version with the given model, config, and toolset and returns its version number. The
# instruction SHA comes from the config folder. Leaves the live version unchanged unless the caller activates it
# afterwards.
function Invoke-DeployNewVersion {
    param(
        [Parameter(Mandatory)] [string] $Model,
        [Parameter(Mandatory)] [string] $Config,
        [Parameter(Mandatory)] [ValidateSet('1', '2')] [string] $Toolset
    )
    $instructionSha = [string](Get-ContosoQuery -Name config-info -Arguments @('config', $Config) -Query instruction_sha)
    if (-not $instructionSha) {
        Exit-Script 6 "src/agent/.agent_configs/$Config does not exist."
    }
    $settings = [ordered]@{
        AZURE_AI_MODEL_DEPLOYMENT_NAME = $Model
        CONTOSO_CONFIGURATION          = $Config
        CONTOSO_INSTRUCTION_SHA        = $instructionSha
        CONTOSO_TOOLSET                = $Toolset
    }
    $previous = [ordered]@{}
    foreach ($name in $settings.Keys) {
        $previous[$name] = Get-AzdValue $name
    }
    foreach ($name in $settings.Keys) {
        azd env set $name $settings[$name] | Out-Null
    }
    $PSNativeCommandUseErrorActionPreference = $false
    azd deploy contoso-travel --no-prompt | Out-Host
    $status = $LASTEXITCODE
    $newVersion = Get-AzdValue AGENT_CONTOSO_TRAVEL_VERSION
    $PSNativeCommandUseErrorActionPreference = $true
    foreach ($name in $previous.Keys) {
        azd env set $name $previous[$name] | Out-Null
    }
    if ($status -ne 0) {
        Exit-Script $status 'Deploying contoso-travel failed; the azd environment keeps its previous model and configuration.'
    }
    if (-not $newVersion) {
        Exit-Script 1 'azd deploy did not record AGENT_CONTOSO_TRAVEL_VERSION.'
    }
    $newVersion
}

function Invoke-SmokeTest {
    param([Parameter(Mandatory)] [string] $Version)
    Push-Location -LiteralPath (Join-Path $RepoRoot 'src/agent')
    try {
        azd ai agent invoke --version $Version --protocol responses --new-session --new-conversation --no-prompt $SmokePrompt | Out-Host
    }
    finally {
        Pop-Location
    }
}
