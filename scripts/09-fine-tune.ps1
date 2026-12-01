#Requires -Version 7.6
<#
.SYNOPSIS
  Build a fine-tuned student: teach a smaller model (gpt-4.1-mini) from a teacher version's reviewed answers.
.DESCRIPTION
  The PowerShell twin of scripts/09-fine-tune.sh. Run it with: pwsh -File scripts/09-fine-tune.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Position = 0)] [string] $Phase,
    [string] $TeacherLabel,
    [switch] $Activate,
    [string] $Environment,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Build a fine-tuned student: teach a smaller model (gpt-4.1-mini) from a teacher
version's reviewed answers.

Usage: pwsh -File scripts/09-fine-tune.ps1 PHASE [-TeacherLabel v1|v3|v3-tools] [-Activate] [-Environment contoso-travel-NNNNNN]

Phases, in order:
  generate  Ask the teacher the 48 training questions (fresh conversation each time).
  harvest   Collect those answers from traces and pre-fill a review sheet.
  curate    Check your review and write the training and validation files.
  submit    Start one fine-tuning job (or reuse the one already started).
  status    Show the job and its recent logs.
  deploy    Deploy the finished model.
  agent     Create the student agent version.

-TeacherLabel picks whose answers the student learns from (default v1).
Pass it on generate; later phases remember it. The student keeps the teacher's
instructions and changes only the model, so it's one step from the teacher:
  teacher v1 -> label v2-alt,     deployment contoso-student
  teacher v3 -> label v3-student, deployment contoso-student-v3
  teacher v3-tools -> label v3-tools-student, deployment contoso-student-v3-tools

Testing questions are never used for training. Everything private (answers,
review decisions, training files, job IDs) stays under
.azure/<environment>/fine-tune/<teacher>/. The portal keeps its current version
unless you pass -Activate to the agent phase.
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
if ($Phase -cnotin 'generate', 'harvest', 'curate', 'submit', 'status', 'deploy', 'agent') {
    [Console]::Error.WriteLine("Unknown phase: $Phase")
    [Console]::Error.WriteLine($usage)
    exit 2
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    if ($TeacherLabel -and $TeacherLabel -cnotin 'v1', 'v3', 'v3-tools') {
        Exit-Script 2 "Teacher must be v1, v3, or v3-tools; got $TeacherLabel."
    }

    $session = Use-Environment $Environment
    $environmentName = $session.Name
    $subscriptionId = $session.SubscriptionId
    $projectEndpoint = $session.ProjectEndpoint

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

    function Get-UtcNow {
        [DateTime]::UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", [Globalization.CultureInfo]::InvariantCulture)
    }

    # src/training/trace-dataset.cs turns traces into the review sheet and the review into training files.
    function Invoke-TraceDataset {
        param([Parameter(Mandatory)] [string[]] $Arguments)
        dotnet run --file (Join-Path $RepoRoot 'src/training/trace-dataset.cs') -- @Arguments
    }

    # An azd environment value that a phase needs; stops the script when provisioning did not record it.
    function Get-RequiredSetting {
        param([Parameter(Mandatory)] [string] $Name)
        $value = Get-AzdValue $Name
        if (-not $value) {
            Exit-Script 3 "$Name is not set in $environmentName. Provision the environment first: azd provision"
        }
        $value
    }

    # The remaining units of one Cognitive Services quota in the session region, or $null when Azure returns no such
    # record.
    function Get-QuotaRemaining {
        param([Parameter(Mandatory)] [string] $Name)
        $location = Get-RequiredSetting AZURE_LOCATION
        $url = "https://management.azure.com/subscriptions/$subscriptionId/providers/Microsoft.CognitiveServices/locations/$location/usages?api-version=2025-06-01"
        $values = @(az rest --method get --url $url --query "value[?name.value=='$Name'] | [0].[limit, currentValue]" -o tsv)
        if ($values.Count -lt 2 -or -not $values[0] -or -not $values[1]) {
            return $null
        }
        [int]($values[0] -replace '\..*\z', '') - [int]($values[1] -replace '\..*\z', '')
    }

    # The model deployments of the session's Foundry account.
    function Get-DeploymentsUrl {
        $account = Get-RequiredSetting AZURE_AI_ACCOUNT_NAME
        "https://management.azure.com/subscriptions/$subscriptionId/resourceGroups/$($session.ResourceGroup)/providers/Microsoft.CognitiveServices/accounts/$account/deployments"
    }

    $stateDir = ($session.StateRoot -replace '\\', '/') + '/fine-tune'
    New-Item -ItemType Directory -Force -Path $stateDir | Out-Null
    $teacherFile = "$stateDir/teacher-label.txt"
    $teacher = if ($TeacherLabel) { $TeacherLabel } elseif (Test-Path -LiteralPath $teacherFile -PathType Leaf) { Read-TextFile $teacherFile } else { 'v1' }
    switch -CaseSensitive ($teacher) {
        'v1' { $studentLabel = 'v2-alt'; $studentDeployment = 'contoso-student' }
        'v3' { $studentLabel = 'v3-student'; $studentDeployment = 'contoso-student-v3' }
        'v3-tools' { $studentLabel = 'v3-tools-student'; $studentDeployment = 'contoso-student-v3-tools' }
        default { Exit-Script 2 "Teacher must be v1, v3, or v3-tools; got $teacher." }
    }
    if ($TeacherLabel -and (Test-NonEmptyFile $teacherFile) -and (Read-TextFile $teacherFile) -cne $TeacherLabel -and $Phase -cne 'generate') {
        Exit-Script 2 "This fine-tune run uses teacher $(Read-TextFile $teacherFile). Run generate -TeacherLabel $TeacherLabel to start a new one."
    }
    $teacherVersion, $teacherModel, $teacherConfig, $instructionName, $instructionFile, $teacherToolset = Get-ContosoQuery -Name config-info `
        -Arguments @('label', $teacher) -Query 'version,model,config,instruction_name,instruction_file,toolset'
    if (-not $teacherVersion) {
        Exit-Script 9 "Teacher $teacher is not built yet in $environmentName."
    }
    if (-not $instructionFile) {
        Exit-Script 6 "src/agent/.agent_configs/$teacherConfig does not exist."
    }
    # The student keeps the teacher's tools: its training rows describe them, and its agent version runs them.
    $teacherToolset = if ($teacherToolset) { [string]$teacherToolset } else { '1' }
    # v3 and v3-tools share a config folder, so each student gets its own.
    $studentConfig = if ($teacher -ceq 'v1') { 'student' } else { "$teacherConfig-$studentLabel" }

    $runDir = "$stateDir/$teacher"
    New-Item -ItemType Directory -Force -Path $runDir | Out-Null
    $questionsFile = 'data/questions/training.jsonl'
    $holdoutFile = 'data/questions/testing.jsonl'
    $scopeFile = 'data/fine-tuning-review.json'
    $rawFile = "$runDir/traces.raw.json"
    $candidatesFile = "$runDir/traces.candidates.jsonl"
    $reviewFile = "$runDir/traces.review.jsonl"
    $trainFile = "$runDir/train.jsonl"
    $validationFile = "$runDir/validation.jsonl"
    $provenanceFile = "$runDir/provenance.json"
    $jobIdFile = "$runDir/job-id.txt"
    Write-Host "Teacher: $teacher (contoso-travel version $teacherVersion, $teacherModel, toolset $teacherToolset). Student: $studentLabel on $studentDeployment."

    switch -CaseSensitive ($Phase) {
        'generate' {
            Write-TextFile $teacherFile $teacher
            Write-TextFile "$runDir/generation-start.txt" (Get-UtcNow)
            Invoke-ContosoApp run-questions @('--set', 'training', '--version', $teacherVersion, '--repeats', '1') | Out-Null
            if ($LASTEXITCODE -ne 0) {
                exit $LASTEXITCODE
            }
            Write-TextFile "$runDir/generation-complete.txt" (Get-UtcNow)
            Write-Host "Asked $teacher all training questions without changing the portal."
            Write-Host 'Wait a few minutes for traces to arrive, then run: pwsh -File scripts/09-fine-tune.ps1 harvest'
        }

        'harvest' {
            if (-not (Test-Path -LiteralPath "$runDir/generation-start.txt" -PathType Leaf)) {
                Exit-Script 10 'Run the generate phase first.'
            }
            $startTime = Read-TextFile "$runDir/generation-start.txt"
            $endTime = if (Test-Path -LiteralPath "$runDir/generation-complete.txt" -PathType Leaf) { Read-TextFile "$runDir/generation-complete.txt" } else { Get-UtcNow }
            $workspaceResourceId = Get-RequiredSetting AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID
            $workspaceId = [string](az monitor log-analytics workspace show --ids $workspaceResourceId --query customerId -o tsv)
            # One line with single-quoted strings, so that az.cmd receives it intact; printed one clause per line.
            $query = "AppGenAIContent | where TimeGenerated between (datetime($startTime) .. (datetime($endTime) + 15m)) | where AgentName == 'contoso-travel' | where ModelName startswith '$teacherModel' | where isnotempty(InputMessages) and isnotempty(OutputMessages) | project TimeGenerated, TraceId, SpanId, ParentSpanId, AgentName, ModelName, RoleName, InputMessages, OutputMessages | order by TimeGenerated asc"
            Write-Host "KQL harvest query:`n$($query -replace ' \| ', "`n| ")"
            # Install the log-analytics extension silently so its prompt never lands in the JSON output. The redirect
            # keeps az's UTF-8 bytes.
            $previousInstall = $env:AZURE_EXTENSION_USE_DYNAMIC_INSTALL
            $env:AZURE_EXTENSION_USE_DYNAMIC_INSTALL = 'yes_without_prompt'
            try {
                az monitor log-analytics query --workspace $workspaceId --analytics-query $query -o json > $rawFile
            }
            finally {
                $env:AZURE_EXTENSION_USE_DYNAMIC_INSTALL = $previousInstall
            }
            Invoke-TraceDataset @('transform', '--raw', $rawFile, '--holdout', $holdoutFile, '--questions', $questionsFile, '--candidates', $candidatesFile, '--review', $reviewFile)
            Write-Host "Your turn to review: open $reviewFile."
            Write-Host 'Category and split are pre-filled. For each answer you would be happy to teach,'
            Write-Host 'set accepted to true, give it a review score, tick every check, and write a short reason.'
            Write-Host 'You need at least 30 training and 6 validation answers before curate.'
        }

        'curate' {
            if (-not (Test-Path -LiteralPath $reviewFile -PathType Leaf)) {
                Exit-Script 11 "Run harvest and complete $reviewFile first."
            }
            Invoke-TraceDataset @(
                'curate', '--candidates', $candidatesFile, '--review', $reviewFile, '--holdout', $holdoutFile, '--scope', $scopeFile,
                '--instructions', $instructionFile, '--teacher-version', $teacherVersion, '--teacher-model', $teacherModel,
                '--toolset', $teacherToolset,
                '--train', $trainFile, '--validation', $validationFile, '--provenance', $provenanceFile)
            Write-Host 'Training files are ready. Next: pwsh -File scripts/09-fine-tune.ps1 submit'
        }

        'submit' {
            if (-not (Test-NonEmptyFile $trainFile) -or -not (Test-NonEmptyFile $validationFile) -or -not (Test-NonEmptyFile $provenanceFile)) {
                Exit-Script 12 'Run curate successfully before submit.'
            }
            if (Test-NonEmptyFile $jobIdFile) {
                $previousJob = Read-TextFile $jobIdFile
                # A job whose status cannot be read is reused: another submission would start a second billable job.
                $PSNativeCommandUseErrorActionPreference = $false
                azd ai finetuning jobs show --project-endpoint $projectEndpoint --subscription $subscriptionId `
                    --id $previousJob --output json 2>$null > "$runDir/job-status.raw.log"
                $previousStatus = [string](Invoke-ContosoApp fine-tune-job @('status', "$runDir/job-status.raw.log", '--query', 'status') 2>$null)
                if ($LASTEXITCODE -ne 0) {
                    $previousStatus = ''
                }
                $PSNativeCommandUseErrorActionPreference = $true
                if ($previousStatus -cne 'failed' -and $previousStatus -cne 'cancelled') {
                    Write-Host "Reusing fine-tuning job $previousJob ($(if ($previousStatus) { $previousStatus } else { 'unknown' }))."
                    exit 0
                }
                Move-Item -LiteralPath $jobIdFile -Destination "$runDir/job-id.$previousJob.$previousStatus.txt" -Force
                Write-Host "Previous job $previousJob $previousStatus; submitting a new one."
            }
            $remaining = Get-QuotaRemaining 'OpenAI.GlobalStandard.gpt4.1-mini-finetune'
            if ($null -eq $remaining) {
                Exit-Script 13 'Fine-tuning quota record was not returned.'
            }
            if ($remaining -lt 10) {
                Exit-Script 14 "Fine-tuning quota is insufficient: remaining=$remaining, required=10."
            }
            Write-Host "Fine-tuning quota remaining: $remaining."
            $submitLog = "$runDir/submit.log"
            $jobConfig = "$runDir/fine-tune-job.yaml"
            $suffix = "contoso-student-$teacher"
            $jobYaml = @"
name: contoso-student-$teacher-training
description: Trace-driven SFT of the Contoso Travel Concierge, taught by $teacher
model: gpt-4.1-mini
method:
  type: supervised
  supervised:
    hyperparameters:
      epochs: 3
seed: 331
suffix: $suffix
extra_body:
  trainingType: GlobalStandard
training_file: local:$trainFile
validation_file: local:$validationFile
"@
            Write-TextFile $jobConfig $jobYaml
            azd ai finetuning jobs submit --project-endpoint $projectEndpoint --subscription $subscriptionId --file $jobConfig --no-prompt |
                Tee-Object -FilePath $submitLog
            $jobId = Select-String -LiteralPath $submitLog -Pattern 'ftjob-[A-Za-z0-9_-]+' -AllMatches -CaseSensitive |
                ForEach-Object { $_.Matches.Value } | Select-Object -Last 1
            if (-not $jobId) {
                azd ai finetuning jobs list --project-endpoint $projectEndpoint --subscription $subscriptionId --top 20 --output json > "$runDir/jobs.json"
                $jobId = [string](Invoke-ContosoApp fine-tune-job @('find', "$runDir/jobs.json", '--suffix', $suffix, '--query', 'job_id'))
            }
            if (-not $jobId) {
                Exit-Script 17 "Submission returned no recoverable job ID; inspect $submitLog."
            }
            Write-TextFile $jobIdFile $jobId
            Write-Host "Fine-tuning job submitted: $jobId"
            Write-Host 'Run the status phase later; this script does not poll indefinitely.'
        }

        'status' {
            if (-not (Test-NonEmptyFile $jobIdFile)) {
                Exit-Script 18 'No persisted job ID. Run submit first.'
            }
            azd ai finetuning jobs show --project-endpoint $projectEndpoint --subscription $subscriptionId `
                --id (Read-TextFile $jobIdFile) --logs --output json | Tee-Object -FilePath "$runDir/job-status.json"
        }

        'deploy' {
            if (-not (Test-NonEmptyFile $jobIdFile)) {
                Exit-Script 19 'No persisted job ID. Run submit first.'
            }
            $jobId = Read-TextFile $jobIdFile
            $rawStatus = "$runDir/job-status.raw.log"
            azd ai finetuning jobs show --project-endpoint $projectEndpoint --subscription $subscriptionId --id $jobId --output json > $rawStatus
            # The app keeps the JSON part of azd's output in job-status.json and stops when there is none.
            $jobStatus = [string](Invoke-ContosoApp fine-tune-job @('status', $rawStatus, '--save', "$runDir/job-status.json", '--query', 'status'))
            if ($LASTEXITCODE -ne 0) {
                exit 20
            }
            if ($jobStatus -cne 'succeeded') {
                Exit-Script 21 "Fine-tuning job $jobId is $(if ($jobStatus) { $jobStatus } else { 'unknown' }), not succeeded."
            }
            $deploymentsUrl = Get-DeploymentsUrl
            $existing = [string](az rest --method get --url "${deploymentsUrl}?api-version=2025-06-01" `
                    --query "value[?name=='$studentDeployment'] | [0].properties.provisioningState" -o tsv)
            if ($existing -ceq 'Succeeded') {
                Write-Host "Reusing $studentDeployment deployment."
            }
            else {
                $remaining = Get-QuotaRemaining 'OpenAI.DeveloperTier.gpt4.1-mini-finetune'
                if ($null -eq $remaining) {
                    Exit-Script 19 'Student deployment quota record was not returned.'
                }
                if ($remaining -lt 120) {
                    Exit-Script 20 "Student deployment quota is insufficient: remaining=$remaining, required=120 (100 target + 20 reserve)."
                }
                azd ai finetuning jobs deploy --project-endpoint $projectEndpoint --subscription $subscriptionId `
                    --job-id $jobId --deployment-name $studentDeployment `
                    --model-format OpenAI --sku DeveloperTier --capacity 100 --version 1 --no-prompt
            }
            Write-Host 'Next: pwsh -File scripts/09-fine-tune.ps1 agent'
        }

        'agent' {
            $deploymentsUrl = Get-DeploymentsUrl
            # Read the state from the list, as deploy does: a deployment that does not exist yet reads as empty instead
            # of failing az rest with Not Found.
            $studentState = [string](az rest --method get --url "${deploymentsUrl}?api-version=2025-06-01" `
                    --query "value[?name=='$studentDeployment'] | [0].properties.provisioningState" -o tsv)
            if (-not $studentState) {
                Exit-Script 21 "$studentDeployment is not deployed yet. Run: pwsh -File scripts/09-fine-tune.ps1 deploy"
            }
            if ($studentState -cne 'Succeeded') {
                Exit-Script 21 "$studentDeployment is not ready: $studentState"
            }
            if ($studentConfig -cne 'student') {
                New-Item -ItemType Directory -Force -Path "src/agent/.agent_configs/$studentConfig" | Out-Null
                Write-TextFile "src/agent/.agent_configs/$studentConfig/metadata.yaml" "model: $studentDeployment`ninstruction_file: ../$teacherConfig/$instructionName"
            }
            $version = Get-VersionFor $studentLabel
            if ($version) {
                Write-Host "Reusing $studentLabel (contoso-travel version $version)."
            }
            else {
                $previousLive = Get-LiveVersion
                $version = Invoke-DeployNewVersion -Model $studentDeployment -Config $studentConfig -Toolset $teacherToolset
                Set-RememberedVersion -Label $studentLabel -Version $version -Model $studentDeployment -Config $studentConfig -Toolset $teacherToolset
                if (-not $Activate) {
                    Invoke-GoLive $previousLive
                }
            }
            if ($Activate) {
                Invoke-GoLive $version
            }
            Invoke-SmokeTest $version
            Write-Host "Next: pwsh -File scripts/07-score.ps1 run -Label $studentLabel"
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
