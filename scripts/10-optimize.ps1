#Requires -Version 7.6
<#
.SYNOPSIS
  Let Agent Optimizer try better instructions for the version you picked.
.DESCRIPTION
  The PowerShell twin of scripts/10-optimize.sh. Run it with: pwsh -File scripts/10-optimize.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Phase,
    [string] $FromLabel = 'v1',
    [string] $Candidate,
    [switch] $Watch,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Let Agent Optimizer try better instructions for the version you picked.

Usage: pwsh -File scripts/10-optimize.ps1 PHASE [-FromLabel LABEL] [-Candidate ID] [-Watch]
                                          [-Environment contoso-travel-NNNNNN]

Phases:
  submit  Start one optimizer job (4 candidates) from the chosen version: your
          best version so far, v1 for the first round. It practices on the 24
          practice questions, never the testing ones. A second round from
          another version (for example -FromLabel v3-tools) starts a new job
          and keeps the first job's files under optimizer/runs/.
  status  Show the current job and each candidate's practice score. Add -Watch
          to keep checking until the job finishes.
  apply   Download one candidate's files into src/agent/.agent_configs/<ID>/.

Nothing goes live here. Read every candidate, then use scripts/11-promote.ps1 to
turn the one you trust into v3 (v4 in the second round) and retest it on the
testing questions. The optimizer request is written by src/scripts/optimize-request.cs.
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
    if ($Phase -cnotin 'submit', 'status', 'apply') {
        Exit-Script 2 "Unknown phase: $Phase"
    }
    if ($Phase -ceq 'submit') {
        Get-LabelKey $FromLabel | Out-Null
    }
    if ($Phase -ceq 'apply' -and -not $Candidate) {
        Exit-Script 2 'Pass -Candidate <ID> from the status output.'
    }

    # State files have LF line endings and no byte order mark, so the bash twin can read them too.
    function Read-TextFile {
        param([Parameter(Mandatory)] [string] $Path)
        ([string](Get-Content -LiteralPath $Path -Raw)) -replace '[\r\n]+\z', ''
    }

    function Write-TextFile {
        param([Parameter(Mandatory)] [string] $Path, [Parameter(Mandatory)] [AllowEmptyString()] [string] $Text)
        Set-Content -LiteralPath $Path -Value (($Text -replace "`r`n", "`n") + "`n") -NoNewline -Encoding utf8NoBOM
    }

    function Test-NonEmptyFile {
        param([Parameter(Mandatory)] [string] $Path)
        (Test-Path -LiteralPath $Path -PathType Leaf) -and (Get-Item -LiteralPath $Path).Length -gt 0
    }

    # Like cmp -s: both files exist and hold the same bytes.
    function Test-SameFile {
        param([Parameter(Mandatory)] [string] $Left, [Parameter(Mandatory)] [string] $Right)
        (Test-Path -LiteralPath $Left -PathType Leaf) -and (Test-Path -LiteralPath $Right -PathType Leaf) -and
        (Get-FileHash -LiteralPath $Left).Hash -ceq (Get-FileHash -LiteralPath $Right).Hash
    }

    # Like diff -rq: both folders hold the same files and folders with the same bytes.
    function Test-SameFolder {
        param([Parameter(Mandatory)] [string] $Left, [Parameter(Mandatory)] [string] $Right)
        if (-not (Test-Path -LiteralPath $Left -PathType Container) -or -not (Test-Path -LiteralPath $Right -PathType Container)) {
            return $false
        }
        $leftRoot = (Resolve-Path -LiteralPath $Left).ProviderPath
        $rightRoot = (Resolve-Path -LiteralPath $Right).ProviderPath
        $leftItems = @(Get-ChildItem -LiteralPath $leftRoot -Recurse -Force | ForEach-Object { [IO.Path]::GetRelativePath($leftRoot, $_.FullName) } | Sort-Object)
        $rightItems = @(Get-ChildItem -LiteralPath $rightRoot -Recurse -Force | ForEach-Object { [IO.Path]::GetRelativePath($rightRoot, $_.FullName) } | Sort-Object)
        if (($leftItems -join "`n") -cne ($rightItems -join "`n")) {
            return $false
        }
        foreach ($item in $leftItems) {
            $leftPath = Join-Path $leftRoot $item
            if ((Test-Path -LiteralPath $leftPath -PathType Leaf) -and -not (Test-SameFile $leftPath (Join-Path $rightRoot $item))) {
                return $false
            }
        }
        $true
    }

    # azd ai agent optimize writes the job's starting point into src/agent/.agent_configs/baseline (submit and apply)
    # and the candidate into its own folder (apply). Every version deploys from its own folder, so keep a copy of them
    # all first and put back any folder that changed.
    function Save-AgentConfigs {
        param([Parameter(Mandatory)] [string] $Path)
        if (Test-Path -LiteralPath $Path) {
            Remove-Item -LiteralPath $Path -Recurse -Force
        }
        Copy-Item -LiteralPath src/agent/.agent_configs -Destination $Path -Recurse -Force
    }

    function Restore-AgentConfigs {
        param([Parameter(Mandatory)] [string] $Path, [string] $Except)
        $savedFolders = Get-ChildItem -LiteralPath $Path -Directory -Force | Where-Object { -not $_.Name.StartsWith('.') } | Sort-Object Name
        foreach ($saved in $savedFolders) {
            if ($Except -and $saved.Name -ceq $Except) {
                continue
            }
            $current = "src/agent/.agent_configs/$($saved.Name)"
            if (-not (Test-SameFolder $saved.FullName $current)) {
                if (Test-Path -LiteralPath $current) {
                    Remove-Item -LiteralPath $current -Recurse -Force
                }
                Copy-Item -LiteralPath $saved.FullName -Destination $current -Recurse -Force
                Write-Host "Kept .agent_configs/$($saved.Name) as it was; azd rewrote it, and every version deploys from its own folder."
            }
        }
    }

    $session = Use-Environment $Environment
    $stateDir = ($session.StateRoot -replace '\\', '/') + '/optimizer'
    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    $operationIdFile = "$stateDir/operation-id.txt"
    $agentFolder = Join-Path $RepoRoot 'src/agent'

    switch -CaseSensitive ($Phase) {
        'submit' {
            if (Test-NonEmptyFile $operationIdFile) {
                $previousId = Read-TextFile $operationIdFile
                $previousLabel = if (Test-NonEmptyFile "$stateDir/from-label.txt") { Read-TextFile "$stateDir/from-label.txt" } else { 'v1' }
                if ($previousLabel -ceq $FromLabel) {
                    Write-Host "Reusing optimizer job $previousId from $previousLabel. Check it with: pwsh -File scripts/10-optimize.ps1 status"
                    exit 0
                }
                # A new round from another version: keep the previous job's files, then start a new job.
                $archive = "$stateDir/runs/$previousId"
                New-Item -ItemType Directory -Force -Path $archive | Out-Null
                foreach ($file in 'operation-id.txt', 'from-label.txt', 'submit.log', 'status.json') {
                    if (Test-Path -LiteralPath "$stateDir/$file") {
                        Move-Item -LiteralPath "$stateDir/$file" -Destination "$archive/$file" -Force
                    }
                }
                Write-Host "Kept optimizer job $previousId (from $previousLabel) in $archive."
            }
            $version, $model, $agentConfig = Get-ContosoQuery -Name config-info -Arguments @('label', $FromLabel) -Query 'version,model,config'
            if (-not $version) {
                Exit-Script 9 "$FromLabel has not been built yet in $($session.Name)."
            }
            # Use the request schema, not the removed agent eval.yaml schema.
            Invoke-ContosoApp optimize-request @('--version', $version, '--model', $model, '--config', $agentConfig) | Out-Null
            if ($LASTEXITCODE -ne 0) {
                exit $LASTEXITCODE
            }
            $log = "$stateDir/submit.log"
            $recordedVersion = Get-AzdValue AGENT_CONTOSO_TRAVEL_VERSION
            Save-AgentConfigs "$stateDir/agent_configs.before-submit"
            try {
                azd env set AGENT_CONTOSO_TRAVEL_VERSION $version | Out-Null
                Write-Host "Starting the optimizer from $FromLabel (contoso-travel version $version, model $model)..."
                Push-Location -LiteralPath $agentFolder
                try {
                    azd ai agent optimize --agent contoso-travel --config .eval-practice/request.yaml --no-wait --no-prompt 2>&1 |
                        ForEach-Object { "$_" } | Tee-Object -FilePath (Join-Path $RepoRoot $log)
                }
                finally {
                    Pop-Location
                }
                $operationId = Select-String -LiteralPath $log -Pattern 'opt_[A-Za-z0-9_-]+' -AllMatches -CaseSensitive |
                    ForEach-Object { $_.Matches.Value } | Select-Object -Last 1
                if (-not $operationId) {
                    Exit-Script 8 "No optimizer job ID returned; read $log."
                }
                Write-TextFile $operationIdFile $operationId
                Write-TextFile "$stateDir/from-label.txt" $FromLabel
                Write-Host "Optimizer job started: $operationId"
                Write-Host 'Check it with: pwsh -File scripts/10-optimize.ps1 status'
            }
            finally {
                Restore-AgentConfigs "$stateDir/agent_configs.before-submit"
                azd env set AGENT_CONTOSO_TRAVEL_VERSION $recordedVersion | Out-Null
            }
        }

        'status' {
            if (-not (Test-NonEmptyFile $operationIdFile)) {
                Exit-Script 9 'Run submit first.'
            }
            $operationId = Read-TextFile $operationIdFile
            $statusFile = Join-Path $RepoRoot "$stateDir/status.json"
            # Passing --project-endpoint returns an empty result; azd resolves the project itself.
            $watchFlag = @(if ($Watch) { '--watch' })
            Push-Location -LiteralPath $agentFolder
            try {
                azd ai agent optimize status $operationId @watchFlag --no-prompt
                azd ai agent optimize status $operationId --output json --no-prompt > $statusFile
            }
            finally {
                Pop-Location
            }
            Write-Host ''
            Write-Host "Full details saved to $stateDir/status.json"
            Write-Host 'Read every candidate before choosing one. A higher practice score is a hint, not proof.'
            Write-Host 'Download one with: pwsh -File scripts/10-optimize.ps1 apply -Candidate <ID>'
        }

        'apply' {
            Copy-Item -LiteralPath azure.yaml -Destination "$stateDir/azure.yaml.before-apply" -Force
            Save-AgentConfigs "$stateDir/agent_configs.before-apply"
            Push-Location -LiteralPath $agentFolder
            try {
                azd ai agent optimize apply --agent contoso-travel --candidate $Candidate --no-prompt
            }
            finally {
                Pop-Location
            }
            if (-not (Test-SameFile azure.yaml "$stateDir/azure.yaml.before-apply")) {
                Copy-Item -LiteralPath "$stateDir/azure.yaml.before-apply" -Destination azure.yaml -Force
                Write-Host 'Kept azure.yaml unchanged; versions pick their config through CONTOSO_CONFIGURATION.'
            }
            Restore-AgentConfigs "$stateDir/agent_configs.before-apply" -Except $Candidate
            if (-not (Test-NonEmptyFile "src/agent/.agent_configs/$Candidate/metadata.yaml")) {
                Exit-Script 10 "Candidate files did not arrive in src/agent/.agent_configs/$Candidate/."
            }
            # 11-promote deploy keeps the toolset of the version this job started from.
            $fromLabel = if (Test-NonEmptyFile "$stateDir/from-label.txt") { Read-TextFile "$stateDir/from-label.txt" } else { 'v1' }
            New-Item -ItemType Directory -Force -Path "$stateDir/candidates" | Out-Null
            Write-TextFile "$stateDir/candidates/$Candidate.from-label" $fromLabel
            $promoteLabel = if (Get-VersionFor v3) { 'v4' } else { 'v3' }
            Write-Host "Candidate files: src/agent/.agent_configs/$Candidate/"
            Write-Host 'Compare its instructions.md with the instructions of the version it started from, then run:'
            Write-Host "  pwsh -File scripts/11-promote.ps1 deploy -Candidate $Candidate -Label $promoteLabel"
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
