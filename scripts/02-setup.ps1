#Requires -Version 7.6
<#
.SYNOPSIS
  Provision and deploy a reproducible Contoso Travel session environment.
.DESCRIPTION
  The PowerShell twin of scripts/02-setup.sh. Run it with: pwsh -File scripts/02-setup.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string] $Subscription = $env:CONTOSO_SUBSCRIPTION,
    [string] $Location = $env:CONTOSO_LOCATION,
    [string] $Suffix,
    [switch] $Yes,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Provision and deploy a reproducible Contoso Travel session environment.

Usage: pwsh -File scripts/02-setup.ps1 [-Subscription NAME_OR_ID] [-Location REGION] [-Suffix NNNNNN] [-Yes]

The command validates the repository, signs you in only if needed, proposes the
active Azure subscription and eastus2 as defaults, runs preflight, and creates
the azd environment contoso-travel-NNNNNN with a random suffix. azd up then
builds the complete environment in resource group rg-contoso-travel-NNNNNN: all
five model deployments, monitoring, Hosted Agent v1, and the portal.

-Suffix NNNNNN resumes that environment and keeps its subscription and region.
Once v1 is recorded, setup runs azd provision and azd deploy web instead of
azd up, so it never creates a second agent version (running azd up yourself
always does). Parameters and CONTOSO_SUBSCRIPTION/CONTOSO_LOCATION override the
defaults. Use -Yes to accept the resolved values without an interactive
confirmation. The full log is saved to .azure/<environment>/setup.log.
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
$pendingLog = ''
try {
    if ($Suffix -and $Suffix -cnotmatch '\A[0-9]{6}\z') {
        Exit-Script 3 'Suffix must contain exactly six digits.'
    }

    $pwsh = (Get-Process -Id $PID).Path
    $totalSteps = 5
    $currentStep = 0
    $environmentName = ''
    # Steps log here until the environment exists, then to .azure/<environment>/setup.log. A failure before that
    # shows the last lines of the log, and the pending log goes away on exit, like the old temporary log.
    New-Item -ItemType Directory -Force -Path '.azure' | Out-Null
    $pendingLog = Join-Path '.azure' "setup-$PID.log"
    $setupLog = $pendingLog
    New-Item -ItemType File -Force -Path $setupLog | Out-Null

    # Ends a step's script block with an exit code and a message for the log.
    function Exit-Step {
        param([Parameter(Mandatory)] [int] $Status, [Parameter(Mandatory)] [string] $Message)
        $global:LASTEXITCODE = $Status
        throw $Message
    }

    # Runs one step with its output in the log only, and shows the last lines if it fails. -Visible also shows the
    # output while it runs: azd up takes several minutes. A failed step ends the script with its exit code.
    function Invoke-Step {
        param([Parameter(Mandatory)] [string] $Label, [Parameter(Mandatory)] [scriptblock] $Action, [switch] $Visible)
        $script:currentStep++
        Write-Host "[$script:currentStep/$totalSteps] $Label..."
        $global:LASTEXITCODE = 0
        try {
            if ($Visible) {
                & $Action 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $setupLog -Append | Out-Host
            }
            else {
                & $Action *>&1 | ForEach-Object { "$_" } | Add-Content -LiteralPath $setupLog
            }
            Write-Host '  Ready.'
            return
        }
        catch {
            $status = if ($LASTEXITCODE) { $LASTEXITCODE } else { 1 }
            Add-Content -LiteralPath $setupLog -Value $_.Exception.Message
        }
        if ($Visible) {
            [Console]::Error.WriteLine('  Failed.')
        }
        else {
            [Console]::Error.WriteLine('  Failed. Last output:')
            Get-Content -LiteralPath $setupLog -Tail 40 | ForEach-Object { [Console]::Error.WriteLine($_) }
        }
        if ($setupLog -ne $pendingLog) {
            [Console]::Error.WriteLine("  Full log: $setupLog")
        }
        if ($environmentName -and (Test-Path -LiteralPath (Join-Path '.azure' $environmentName) -PathType Container)) {
            [Console]::Error.WriteLine("  Resume: pwsh -File scripts/02-setup.ps1 -Suffix $($environmentName.Split('-')[-1])")
        }
        exit $status
    }

    $validate = Join-Path $PSScriptRoot '01-validate.ps1'
    if (Test-Path -LiteralPath $validate) {
        Invoke-Step 'Validating the local environment' { & $pwsh -NoProfile -File $validate }
    }
    else {
        $currentStep++
        Write-Host "[$currentStep/$totalSteps] Validating the local environment... skipped: scripts/01-validate.ps1 does not exist yet."
    }

    $PSNativeCommandUseErrorActionPreference = $false
    az account show --only-show-errors *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Signing in to Azure CLI...'
        az login --use-device-code
        if ($LASTEXITCODE -ne 0) {
            Exit-Script $LASTEXITCODE 'Azure CLI sign-in failed.'
        }
    }
    azd auth login --check-status --no-prompt *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Signing in to Azure Developer CLI...'
        azd auth login
        if ($LASTEXITCODE -ne 0) {
            Exit-Script $LASTEXITCODE 'Azure Developer CLI sign-in failed.'
        }
    }

    # A resumed environment keeps its subscription and region; parameters may only repeat them.
    $storedSubscription = ''
    $storedLocation = ''
    if ($Suffix) {
        $environmentName = "contoso-travel-$Suffix"
        if (Test-Path -LiteralPath (Join-Path '.azure' $environmentName) -PathType Container) {
            $storedSubscription = Get-AzdValue AZURE_SUBSCRIPTION_ID -Environment $environmentName
            $storedLocation = Get-AzdValue AZURE_LOCATION -Environment $environmentName
        }
    }
    if ($storedSubscription -and $Subscription) {
        $requestedSubscription = [string](az account show --subscription $Subscription --query id -o tsv)
        if ($LASTEXITCODE -ne 0) {
            Exit-Script 3 "Cannot use subscription $Subscription."
        }
        if ($requestedSubscription -ne $storedSubscription) {
            Exit-Script 3 "$environmentName uses subscription $storedSubscription, not $Subscription. Resume without -Subscription, or start a new environment."
        }
    }
    if ($storedLocation -and $Location -and $Location -ne $storedLocation) {
        Exit-Script 3 "$environmentName is in $storedLocation, not $Location. Resume without -Location, or start a new environment."
    }
    if (-not $Subscription) {
        $Subscription = $storedSubscription
    }
    if (-not $Location) {
        $Location = $storedLocation
    }
    if (-not $Subscription) {
        # The active subscription's ID, not its name: several subscriptions can share a name.
        $Subscription = [string](az account show --query id -o tsv)
    }
    if (-not $Location) {
        $Location = 'eastus2'
    }
    $PSNativeCommandUseErrorActionPreference = $true

    if (-not $Yes) {
        if ([Console]::IsInputRedirected) {
            Exit-Script 2 'Interactive confirmation requires a terminal. Pass -Yes to use the resolved target.'
        }
        Write-Host ''
        if ($storedSubscription -and $storedLocation) {
            Write-Host "Resuming $environmentName in its subscription and region."
        }
        else {
            Write-Host 'Azure target (press Enter to keep each default):'
            $response = Read-Host "  Subscription [$Subscription]"
            if ($response) {
                $Subscription = $response
            }
            $response = Read-Host "  Location [$Location]"
            if ($response) {
                $Location = $response
            }
        }
        Write-Host "  Subscription: $Subscription"
        Write-Host "  Location: $Location"
        $response = Read-Host 'Run preflight and create billable Azure resources? [y/N]'
        if ($response -notmatch '\A[Yy]\z') {
            Write-Host 'Setup cancelled before resource creation.'
            exit 0
        }
    }
    else {
        Write-Host "Azure target: $Subscription in $Location"
    }
    $Location = $Location.ToLowerInvariant()

    Invoke-Step 'Checking Azure capacity and prerequisites' {
        & $pwsh -NoProfile -File (Join-Path $PSScriptRoot 'preflight.ps1') -Subscription $Subscription -Location $Location
    }

    $subscriptionId = [string](az account show --subscription $Subscription --query id -o tsv)
    az account set --subscription $subscriptionId
    if (-not $environmentName) {
        do {
            $Suffix = '{0:D6}' -f (Get-Random -Minimum 0 -Maximum 1000000)
        } while (Test-Path -LiteralPath (Join-Path '.azure' "contoso-travel-$Suffix"))
        $environmentName = "contoso-travel-$Suffix"
    }

    Invoke-Step "Configuring environment $environmentName" {
        if (Test-Path -LiteralPath (Join-Path '.azure' $environmentName) -PathType Container) {
            azd env select $environmentName --no-prompt
        }
        else {
            azd env new $environmentName --subscription $subscriptionId --location $Location --no-prompt
        }
        azd env set AZURE_SUBSCRIPTION_ID $subscriptionId
        azd env set AZURE_LOCATION $Location
    }
    $environmentLog = Join-Path '.azure' "$environmentName/setup.log"
    Move-Item -LiteralPath $setupLog -Destination $environmentLog -Force
    $setupLog = $environmentLog

    # azd up creates a new agent version on every run, so an environment that recorded v1 only updates the
    # infrastructure and the portal. The postup hook checks the deployment after azd up; run it here too.
    $v1Version = Get-AzdValue CONTOSO_VERSION_V1
    if ($v1Version) {
        Invoke-Step "Updating the infrastructure and the portal; v1 stays version $v1Version" -Visible {
            azd provision --no-prompt
            azd deploy web --no-prompt
            azd hooks run postup --no-prompt
        }
    }
    else {
        Invoke-Step 'Provisioning Azure and deploying Hosted Agent v1 and the portal (azd up)' -Visible {
            azd up --no-prompt
        }
    }

    Invoke-Step 'Verifying the deployed environment' {
        $actualGroup = Get-AzdValue AZURE_RESOURCE_GROUP
        if ($actualGroup -cne "rg-$environmentName") {
            Exit-Step 5 "Expected resource group rg-$environmentName, azd reports $(if ($actualGroup) { $actualGroup } else { 'none' })."
        }
        $provisioningState = [string](az group show --name $actualGroup --subscription $subscriptionId --query properties.provisioningState -o tsv)
        if ($provisioningState -ne 'Succeeded') {
            Exit-Step 6 "Resource group provisioning state is $provisioningState."
        }
        if (-not (Get-AzdValue CONTOSO_VERSION_V1)) {
            Exit-Step 7 'v1 is not recorded. Record it with: azd hooks run postdeploy --service contoso-travel'
        }
    }

    Write-Host ''
    Write-Host 'Contoso Travel environment ready.'
    Write-Host "Environment:      $environmentName"
    Write-Host "Resource group:   rg-$environmentName"
    Write-Host "Agent v1:         contoso-travel version $(Get-AzdValue CONTOSO_VERSION_V1)"
    Write-Host "Web URL:          $(Get-AzdValue WEB_URL)"
    Write-Host "Setup log:        $setupLog"
    Write-Host 'Next:             pwsh -File scripts/03-check.ps1'
    Write-Host "Teardown command: pwsh -File scripts/12-teardown.ps1 -Environment $environmentName"
}
finally {
    if ($pendingLog -and (Test-Path -LiteralPath $pendingLog)) {
        Remove-Item -LiteralPath $pendingLog
    }
    Pop-Location
}
