#Requires -Version 7.6
<#
.SYNOPSIS
  Turn a reviewed optimizer candidate into v3 (or v4 after a second round), try it on Model Router or with the fixed
  tools, or choose which version goes live.
.DESCRIPTION
  The PowerShell twin of scripts/11-promote.sh. Run it with: pwsh -File scripts/11-promote.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Phase,
    [string] $Candidate,
    [string] $Label,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Turn a reviewed optimizer candidate into v3 (or v4 after a second round), try it
on Model Router or with the fixed tools, or choose which version goes live.

Usage:
  pwsh -File scripts/11-promote.ps1 deploy -Candidate ID [-Label v3|v4] [-Environment contoso-travel-NNNNNN]
  pwsh -File scripts/11-promote.ps1 router [-Environment contoso-travel-NNNNNN]
  pwsh -File scripts/11-promote.ps1 tools [-Environment contoso-travel-NNNNNN]
  pwsh -File scripts/11-promote.ps1 go-live -Label v1|v2|v2-quality|v2-alt|v3|v3-router|v3-student|v3-tools|v3-tools-student|v4 [-Environment contoso-travel-NNNNNN]

deploy   Creates one new agent version from src/agent/.agent_configs/<ID>/
         (downloaded by pwsh -File scripts/10-optimize.ps1 apply) and records it as v3,
         or as v4 with -Label v4 for a candidate of the second optimizer round.
         It keeps the toolset of the version the optimizer started from. The
         portal keeps its current version. Retest it with:
         pwsh -File scripts/07-score.ps1 run -Label v3 (or v4)
router   Optional, after v3. Runs v3's exact instructions on Model Router
         (Balanced) and records it as v3-router. One change from v3: the model,
         so it refuses a v3 that already runs on Model Router.
         Retest it with: pwsh -File scripts/07-score.ps1 run -Label v3-router
tools    After v3. Deploys v3's instructions and model with toolset 2, the
         fixed tools in src/agent/ContosoTravel.Agent.Tools/, and records it as
         v3-tools. One change from v3: the tools.
         Retest it with: pwsh -File scripts/07-score.ps1 run -Label v3-tools
go-live  Points the portal and default endpoint at the chosen version. Only do
         this after comparing scores. Older versions stay available, so you can
         switch back the same way.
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
if (-not $Phase) {
    Write-Host $usage
    exit 0
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    if ($Phase -cnotin 'deploy', 'router', 'tools', 'go-live') {
        Exit-Script 2 "Unknown phase $Phase."
    }
    if ($Phase -ceq 'deploy') {
        if (-not $Candidate) {
            Exit-Script 2 'Pass -Candidate <ID>.'
        }
        if (-not $Label) {
            $Label = 'v3'
        }
        if ($Label -cnotin 'v3', 'v4') {
            Exit-Script 2 "deploy records a candidate as v3 or v4; got $Label."
        }
    }
    if ($Phase -ceq 'go-live') {
        if (-not $Label) {
            Exit-Script 2 'Pass -Label v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, v3-tools-student, or v4.'
        }
        Get-LabelKey $Label | Out-Null
    }

    $session = Use-Environment $Environment
    $stateRoot = $session.StateRoot -replace '\\', '/'

    # What the azd environment recorded for a label: version, model, config, instruction file name, and toolset.
    function Get-Recorded {
        param([Parameter(Mandatory)] [string] $Name)
        $values = @(Get-ContosoQuery -Name config-info -Arguments @('label', $Name) -Query 'version,model,config,instruction_name,toolset')
        [pscustomobject]@{
            Version         = [string]$values[0]
            Model           = [string]$values[1]
            Config          = [string]$values[2]
            InstructionName = [string]$values[3]
            Toolset         = if ($values.Count -gt 4 -and $values[4]) { [string]$values[4] } else { '1' }
        }
    }

    switch -CaseSensitive ($Phase) {
        'deploy' {
            $candidateDir = "src/agent/.agent_configs/$Candidate"
            $metadata = "$candidateDir/metadata.yaml"
            if (-not (Test-Path -LiteralPath $metadata -PathType Leaf) -or (Get-Item -LiteralPath $metadata).Length -eq 0) {
                Exit-Script 6 "Run scripts/10-optimize.ps1 apply -Candidate $Candidate first."
            }
            $model = [string](Get-ContosoQuery -Name config-info -Arguments @('config', $Candidate) -Query model)
            if (-not $model) {
                Exit-Script 6 "$metadata does not name a model."
            }
            $recorded = Get-Recorded $Label
            if ($recorded.Version -and $recorded.Config -ceq $Candidate) {
                $version = $recorded.Version
                Write-Host "Reusing $Label (contoso-travel version $version)."
            }
            elseif ($recorded.Version) {
                $hint = if ($Label -ceq 'v3') { ' For a candidate of the second optimizer round, pass -Label v4.' } else { '' }
                Exit-Script 9 "$Label is already contoso-travel version $($recorded.Version) (config $($recorded.Config)).$hint"
            }
            else {
                # A candidate changes only the instructions, so it keeps the tools of the version it started from.
                $fromFile = "$stateRoot/optimizer/candidates/$Candidate.from-label"
                $fromLabel = if (Test-Path -LiteralPath $fromFile -PathType Leaf) { ([string](Get-Content -LiteralPath $fromFile -Raw)).Trim() } else { 'v1' }
                $toolset = Get-ToolsetFor $fromLabel
                Write-Host "The candidate started from $fromLabel, so $Label keeps toolset $toolset."
                $previousLive = Get-LiveVersion
                $version = Invoke-DeployNewVersion -Model $model -Config $Candidate -Toolset $toolset
                Set-RememberedVersion -Label $Label -Version $version -Model $model -Config $Candidate -Toolset $toolset
                Invoke-GoLive $previousLive
            }
            Invoke-SmokeTest $version
            Write-Host "Next: pwsh -File scripts/07-score.ps1 run -Label $Label, then pwsh -File scripts/07-score.ps1 compare"
            if ($Label -ceq 'v3') {
                Write-Host 'Then: pwsh -File scripts/11-promote.ps1 tools (v3 instructions with the fixed tools)'
            }
        }

        'router' {
            $v3 = Get-Recorded v3
            if (-not $v3.Config -or -not $v3.Version) {
                Exit-Script 9 'Build v3 first: pwsh -File scripts/11-promote.ps1 deploy -Candidate <ID>'
            }
            if (-not $v3.InstructionName) {
                Exit-Script 6 "src/agent/.agent_configs/$($v3.Config) does not exist."
            }
            $routerConfig = "$($v3.Config)-router"
            $version = Get-VersionFor v3-router
            if ($version) {
                Write-Host "Reusing v3-router (contoso-travel version $version)."
            }
            elseif ($v3.Model -ceq 'model-router') {
                Exit-Script 9 'v3 already runs on Model Router, so the router step would change nothing. Compare v3 with the version it started from instead.'
            }
            else {
                New-Item -ItemType Directory -Force -Path "src/agent/.agent_configs/$routerConfig" | Out-Null
                # LF and no byte order mark, as the bash twin writes it.
                Set-Content -LiteralPath "src/agent/.agent_configs/$routerConfig/metadata.yaml" -NoNewline -Encoding utf8NoBOM `
                    -Value "model: model-router`ninstruction_file: ../$($v3.Config)/$($v3.InstructionName)`n"
                $previousLive = Get-LiveVersion
                $version = Invoke-DeployNewVersion -Model model-router -Config $routerConfig -Toolset $v3.Toolset
                Set-RememberedVersion -Label v3-router -Version $version -Model model-router -Config $routerConfig -Toolset $v3.Toolset
                Invoke-GoLive $previousLive
            }
            Invoke-SmokeTest $version
            Write-Host 'Next: pwsh -File scripts/07-score.ps1 run -Label v3-router, then pwsh -File scripts/07-score.ps1 compare'
        }

        'tools' {
            $v3 = Get-Recorded v3
            if (-not $v3.Config -or -not $v3.Version) {
                Exit-Script 9 'Build v3 first: pwsh -File scripts/11-promote.ps1 deploy -Candidate <ID>'
            }
            $version = Get-VersionFor v3-tools
            if ($version) {
                Write-Host "Reusing v3-tools (contoso-travel version $version)."
            }
            elseif ($v3.Toolset -ceq '2') {
                Exit-Script 9 'v3 already runs toolset 2, so the tools step would change nothing. Compare v3 with the version it started from instead.'
            }
            else {
                $previousLive = Get-LiveVersion
                # Same config and model as v3; only the toolset changes.
                $version = Invoke-DeployNewVersion -Model $v3.Model -Config $v3.Config -Toolset 2
                Set-RememberedVersion -Label v3-tools -Version $version -Model $v3.Model -Config $v3.Config -Toolset 2
                Invoke-GoLive $previousLive
            }
            Invoke-SmokeTest $version
            Write-Host 'Next: pwsh -File scripts/07-score.ps1 run -Label v3-tools, then pwsh -File scripts/07-score.ps1 compare'
        }

        'go-live' {
            $version = Get-VersionFor $Label
            if (-not $version) {
                Exit-Script 9 "$Label has not been built yet in $($session.Name)."
            }
            Invoke-GoLive $version
            Invoke-SmokeTest $version
            Write-Host "Start a new conversation in the portal to see $Label."
        }
    }
}
catch [System.Management.Automation.NativeCommandExitException] {
    # Like set -e in the bash twin: a failed command ends the script with its exit code.
    exit $_.Exception.ExitCode
}
finally {
    Pop-Location
}
