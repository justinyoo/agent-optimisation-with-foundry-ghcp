#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Build a fine-tuned student: teach a smaller model (gpt-4.1-mini) from a teacher
version's reviewed answers.

Usage: bash scripts/09-fine-tune.sh PHASE [--teacher-label v1|v3|v3-tools] [--activate] [--environment contoso-travel-NNNNNN]

Phases, in order:
  generate  Ask the teacher the 48 training questions (fresh conversation each time).
  harvest   Collect those answers from traces and pre-fill a review sheet.
  curate    Check your review and write the training and validation files.
  submit    Start one fine-tuning job (or reuse the one already started).
  status    Show the job and its recent logs.
  deploy    Deploy the finished model.
  agent     Create the student agent version.

--teacher-label picks whose answers the student learns from (default v1).
Pass it on generate; later phases remember it. The student keeps the teacher's
instructions and changes only the model, so it's one step from the teacher:
  teacher v1 -> label v2-alt,     deployment contoso-student
  teacher v3 -> label v3-student, deployment contoso-student-v3
  teacher v3-tools -> label v3-tools-student, deployment contoso-student-v3-tools

Testing questions are never used for training. Everything private (answers,
review decisions, training files, job IDs) stays under
.azure/<environment>/fine-tune/<teacher>/. The portal keeps its current version
unless you pass --activate to the agent phase.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

phase="${1:-}"
if [[ -n "$phase" ]]; then shift; fi
activate=false
teacher_arg=""
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --activate) activate=true; shift ;;
    --teacher-label) require_value "$@"; teacher_arg="$2"; shift 2 ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
if [[ "$phase" == "--help" || "$phase" == "-h" || -z "$phase" ]]; then
  usage
  exit 0
fi
case "$phase" in
  generate|harvest|curate|submit|status|deploy|agent) ;;
  *) printf 'Unknown phase: %s\n' "$phase" >&2; usage >&2; exit 2 ;;
esac
case "$teacher_arg" in
  ""|v1|v3|v3-tools) ;;
  *) fail 2 "Teacher must be v1, v3, or v3-tools; got $teacher_arg." ;;
esac

use_environment "$environment_arg"

state_dir="$state_root/fine-tune"
mkdir -p "$state_dir"
teacher_file="$state_dir/teacher-label.txt"
teacher="${teacher_arg:-$(cat "$teacher_file" 2>/dev/null || echo v1)}"
case "$teacher" in
  v1) student_label="v2-alt"; student_deployment="contoso-student" ;;
  v3) student_label="v3-student"; student_deployment="contoso-student-v3" ;;
  v3-tools) student_label="v3-tools-student"; student_deployment="contoso-student-v3-tools" ;;
  *) fail 2 "Teacher must be v1, v3, or v3-tools; got $teacher." ;;
esac
if [[ -n "$teacher_arg" && -s "$teacher_file" && "$(cat "$teacher_file")" != "$teacher_arg" && "$phase" != generate ]]; then
  fail 2 "This fine-tune run uses teacher $(cat "$teacher_file"). Run generate --teacher-label $teacher_arg to start a new one."
fi
teacher_info="$(contoso_app config-info label "$teacher" --query version,model,config,instruction_name,instruction_file,toolset)"
{
  read -r teacher_version || true
  read -r teacher_model || true
  read -r teacher_config || true
  read -r instruction_name || true
  read -r instruction_file || true
  read -r teacher_toolset || true
} <<<"$teacher_info"
[[ -n "$teacher_version" ]] || fail 9 "Teacher $teacher is not built yet in $environment_name."
[[ -n "$instruction_file" ]] || fail 6 "src/agent/.agent_configs/$teacher_config does not exist."
# The student keeps the teacher's tools: its training rows describe them, and its agent version runs them.
teacher_toolset="${teacher_toolset:-1}"
student_config="student"
# v3 and v3-tools share a config folder, so each student gets its own.
[[ "$teacher" == v1 ]] || student_config="$teacher_config-$student_label"

run_dir="$state_dir/$teacher"
mkdir -p "$run_dir"
questions_file="data/questions/training.jsonl"
holdout_file="data/questions/testing.jsonl"
scope_file="data/fine-tuning-review.json"
raw_file="$run_dir/traces.raw.json"
candidates_file="$run_dir/traces.candidates.jsonl"
review_file="$run_dir/traces.review.jsonl"
train_file="$run_dir/train.jsonl"
validation_file="$run_dir/validation.jsonl"
provenance_file="$run_dir/provenance.json"
job_id_file="$run_dir/job-id.txt"
printf 'Teacher: %s (contoso-travel version %s, %s, toolset %s). Student: %s on %s.\n' \
  "$teacher" "$teacher_version" "$teacher_model" "$teacher_toolset" "$student_label" "$student_deployment"

utc_now() {
  date -u '+%Y-%m-%dT%H:%M:%SZ'
}

# src/training/trace-dataset.cs turns traces into the review sheet and the review into training files.
trace_dataset() {
  dotnet run --file "$repo_root/src/training/trace-dataset.cs" -- "$@"
}

# Print an azd environment value that a phase needs, or stop when provisioning did not record it.
require_setting() {
  local value
  value="$(env_value "$1")"
  [[ -n "$value" ]] || fail 3 "$1 is not set in $environment_name. Provision the environment first: azd provision"
  printf '%s' "$value"
}

# Set quota_limit and quota_used for one Cognitive Services quota in the session region; both stay empty when Azure
# returns no such record.
read_quota() {
  local location values
  location="$(require_setting AZURE_LOCATION)"
  values="$(az rest --method get \
    --url "https://management.azure.com/subscriptions/$subscription_id/providers/Microsoft.CognitiveServices/locations/$location/usages?api-version=2025-06-01" \
    --query "value[?name.value=='$1'] | [0].[limit, currentValue]" -o tsv)"
  quota_limit=""
  quota_used=""
  {
    read -r quota_limit || true
    read -r quota_used || true
  } <<<"$values"
}

# Set deployments_url to the model deployments of the session's Foundry account. Helpers that stop the script set
# variables instead of printing: bash clears errexit inside $(...), so a failure there would not stop it.
set_deployments_url() {
  local account
  account="$(require_setting AZURE_AI_ACCOUNT_NAME)"
  deployments_url="https://management.azure.com/subscriptions/$subscription_id/resourceGroups/$resource_group/providers/Microsoft.CognitiveServices/accounts/$account/deployments"
}

case "$phase" in
  generate)
    printf '%s\n' "$teacher" > "$teacher_file"
    utc_now > "$run_dir/generation-start.txt"
    contoso_app run-questions --set training --version "$teacher_version" --repeats 1 >/dev/null
    utc_now > "$run_dir/generation-complete.txt"
    printf 'Asked %s all training questions without changing the portal.\n' "$teacher"
    printf 'Wait a few minutes for traces to arrive, then run: bash scripts/09-fine-tune.sh harvest\n'
    ;;

  harvest)
    [[ -f "$run_dir/generation-start.txt" ]] || {
      printf 'Run the generate phase first.\n' >&2
      exit 10
    }
    start_time="$(cat "$run_dir/generation-start.txt")"
    end_time="$(cat "$run_dir/generation-complete.txt" 2>/dev/null || utc_now)"
    workspace_resource_id="$(require_setting AZURE_LOG_ANALYTICS_WORKSPACE_RESOURCE_ID)"
    # Git Bash on Windows rewrites an argument that starts with / into a Windows path; keep the resource ID intact.
    workspace_id="$(MSYS_NO_PATHCONV=1 az monitor log-analytics workspace show --ids "$workspace_resource_id" --query customerId -o tsv)"
    # One line with single-quoted strings, so that az.cmd on Windows receives it intact; printed one clause per line.
    query="AppGenAIContent | where TimeGenerated between (datetime($start_time) .. (datetime($end_time) + 15m)) | where AgentName == 'contoso-travel' | where ModelName startswith '$teacher_model' | where isnotempty(InputMessages) and isnotempty(OutputMessages) | project TimeGenerated, TraceId, SpanId, ParentSpanId, AgentName, ModelName, RoleName, InputMessages, OutputMessages | order by TimeGenerated asc"
    newline=$'\n'
    printf 'KQL harvest query:\n%s\n' "${query// | /${newline}| }"
    # Install the log-analytics extension silently so its prompt never lands in the JSON output.
    AZURE_EXTENSION_USE_DYNAMIC_INSTALL=yes_without_prompt az monitor log-analytics query \
      --workspace "$workspace_id" \
      --analytics-query "$query" \
      -o json > "$raw_file"
    trace_dataset transform \
      --raw "$raw_file" \
      --holdout "$holdout_file" \
      --questions "$questions_file" \
      --candidates "$candidates_file" \
      --review "$review_file"
    printf 'Your turn to review: open %s.\n' "$review_file"
    printf 'Category and split are pre-filled. For each answer you would be happy to teach,\n'
    printf 'set accepted to true, give it a review score, tick every check, and write a short reason.\n'
    printf 'You need at least 30 training and 6 validation answers before curate.\n'
    ;;

  curate)
    [[ -f "$review_file" ]] || {
      printf 'Run harvest and complete %s first.\n' "$review_file" >&2
      exit 11
    }
    trace_dataset curate \
      --candidates "$candidates_file" \
      --review "$review_file" \
      --holdout "$holdout_file" \
      --scope "$scope_file" \
      --instructions "$instruction_file" \
      --teacher-version "$teacher_version" \
      --teacher-model "$teacher_model" \
      --toolset "$teacher_toolset" \
      --train "$train_file" \
      --validation "$validation_file" \
      --provenance "$provenance_file"
    printf 'Training files are ready. Next: bash scripts/09-fine-tune.sh submit\n'
    ;;

  submit)
    [[ -s "$train_file" && -s "$validation_file" && -s "$provenance_file" ]] || {
      printf 'Run curate successfully before submit.\n' >&2
      exit 12
    }
    if [[ -s "$job_id_file" ]]; then
      previous_job="$(cat "$job_id_file")"
      # A job whose status cannot be read is reused: another submission would start a second billable job.
      azd ai finetuning jobs show \
        --project-endpoint "$project_endpoint" --subscription "$subscription_id" \
        --id "$previous_job" --output json > "$run_dir/job-status.raw.log" 2>/dev/null || true
      previous_status="$(contoso_app fine-tune-job status "$run_dir/job-status.raw.log" --query status 2>/dev/null || true)"
      if [[ "$previous_status" != failed && "$previous_status" != cancelled ]]; then
        printf 'Reusing fine-tuning job %s (%s).\n' "$previous_job" "${previous_status:-unknown}"
        exit 0
      fi
      mv "$job_id_file" "$run_dir/job-id.$previous_job.$previous_status.txt"
      printf 'Previous job %s %s; submitting a new one.\n' "$previous_job" "$previous_status"
    fi
    read_quota OpenAI.GlobalStandard.gpt4.1-mini-finetune
    [[ -n "$quota_limit" && -n "$quota_used" ]] || { printf 'Fine-tuning quota record was not returned.\n' >&2; exit 13; }
    remaining=$(( ${quota_limit%%.*} - ${quota_used%%.*} ))
    if (( remaining < 10 )); then
      printf 'Fine-tuning quota is insufficient: remaining=%d, required=10.\n' "$remaining" >&2
      exit 14
    fi
    printf 'Fine-tuning quota remaining: %d.\n' "$remaining"
    submit_log="$run_dir/submit.log"
    job_config="$run_dir/fine-tune-job.yaml"
    suffix="contoso-student-$teacher"
    cat > "$job_config" <<EOF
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
training_file: local:$train_file
validation_file: local:$validation_file
EOF
    azd ai finetuning jobs submit \
      --project-endpoint "$project_endpoint" \
      --subscription "$subscription_id" \
      --file "$job_config" \
      --no-prompt | tee "$submit_log"
    job_id="$(grep -Eo 'ftjob-[A-Za-z0-9_-]+' "$submit_log" | tail -1 || true)"
    if [[ -z "$job_id" ]]; then
      azd ai finetuning jobs list \
        --project-endpoint "$project_endpoint" --subscription "$subscription_id" \
        --top 20 --output json > "$run_dir/jobs.json"
      job_id="$(contoso_app fine-tune-job find "$run_dir/jobs.json" --suffix "$suffix" --query job_id || true)"
    fi
    [[ -n "$job_id" ]] || { printf 'Submission returned no recoverable job ID; inspect %s.\n' "$submit_log" >&2; exit 17; }
    printf '%s\n' "$job_id" > "$job_id_file"
    printf 'Fine-tuning job submitted: %s\n' "$job_id"
    printf 'Run the status phase later; this script does not poll indefinitely.\n'
    ;;

  status)
    [[ -s "$job_id_file" ]] || { printf 'No persisted job ID. Run submit first.\n' >&2; exit 18; }
    azd ai finetuning jobs show \
      --project-endpoint "$project_endpoint" --subscription "$subscription_id" \
      --id "$(cat "$job_id_file")" --logs --output json | tee "$run_dir/job-status.json"
    ;;

  deploy)
    [[ -s "$job_id_file" ]] || { printf 'No persisted job ID. Run submit first.\n' >&2; exit 19; }
    job_id="$(cat "$job_id_file")"
    raw_status="$run_dir/job-status.raw.log"
    azd ai finetuning jobs show \
      --project-endpoint "$project_endpoint" --subscription "$subscription_id" \
      --id "$job_id" --output json > "$raw_status"
    # The app keeps the JSON part of azd's output in job-status.json and stops when there is none.
    status="$(contoso_app fine-tune-job status "$raw_status" --save "$run_dir/job-status.json" --query status)" || exit 20
    [[ "$status" == "succeeded" ]] || {
      printf 'Fine-tuning job %s is %s, not succeeded.\n' "$job_id" "${status:-unknown}" >&2
      exit 21
    }
    set_deployments_url
    existing="$(az rest --method get --url "$deployments_url?api-version=2025-06-01" \
      --query "value[?name=='$student_deployment'] | [0].properties.provisioningState" -o tsv)"
    if [[ "$existing" == "Succeeded" ]]; then
      printf 'Reusing %s deployment.\n' "$student_deployment"
    else
      read_quota OpenAI.DeveloperTier.gpt4.1-mini-finetune
      [[ -n "$quota_limit" && -n "$quota_used" ]] || { printf 'Student deployment quota record was not returned.\n' >&2; exit 19; }
      remaining=$(( ${quota_limit%%.*} - ${quota_used%%.*} ))
      if (( remaining < 120 )); then
        printf 'Student deployment quota is insufficient: remaining=%d, required=120 (100 target + 20 reserve).\n' "$remaining" >&2
        exit 20
      fi
      azd ai finetuning jobs deploy \
        --project-endpoint "$project_endpoint" --subscription "$subscription_id" \
        --job-id "$job_id" --deployment-name "$student_deployment" \
        --model-format OpenAI --sku DeveloperTier --capacity 100 --version 1 --no-prompt
    fi
    printf 'Next: bash scripts/09-fine-tune.sh agent\n'
    ;;

  agent)
    set_deployments_url
    # Read the state from the list, as deploy does: a deployment that does not exist yet reads as empty instead of
    # failing az rest with Not Found.
    student_state="$(az rest --method get --url "$deployments_url?api-version=2025-06-01" \
      --query "value[?name=='$student_deployment'] | [0].properties.provisioningState" -o tsv)"
    [[ -n "$student_state" ]] || fail 21 "$student_deployment is not deployed yet. Run: bash scripts/09-fine-tune.sh deploy"
    [[ "$student_state" == "Succeeded" ]] || fail 21 "$student_deployment is not ready: $student_state"
    if [[ "$student_config" != student ]]; then
      mkdir -p "src/agent/.agent_configs/$student_config"
      printf 'model: %s\ninstruction_file: ../%s/%s\n' "$student_deployment" "$teacher_config" "$instruction_name" \
        > "src/agent/.agent_configs/$student_config/metadata.yaml"
    fi
    version="$(version_for "$student_label")"
    if [[ -n "$version" ]]; then
      printf 'Reusing %s (contoso-travel version %s).\n' "$student_label" "$version"
    else
      previous_live="$(live_version)"
      deploy_new_version "$student_deployment" "$student_config" "$teacher_toolset"
      version="$new_version"
      remember_version "$student_label" "$version" "$student_deployment" "$student_config" "$teacher_toolset"
      if [[ "$activate" != true ]]; then
        go_live "$previous_live"
      fi
    fi
    if [[ "$activate" == true ]]; then
      go_live "$version"
    fi
    smoke_test "$version"
    printf 'Next: bash scripts/07-score.sh run --label %s\n' "$student_label"
    ;;
esac
