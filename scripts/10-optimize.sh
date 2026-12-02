#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Let Agent Optimizer try better instructions for the version you picked.

Usage: bash scripts/10-optimize.sh PHASE [--from-label LABEL] [--candidate ID] [--watch]
                                  [--environment contoso-travel-NNNNNN]

Phases:
  submit  Start one optimizer job (4 candidates) from the chosen version: your
          best version so far, v1 for the first round. It practices on the 24
          practice questions, never the testing ones. A second round from
          another version (for example --from-label v3-tools) starts a new job
          and keeps the first job's files under optimizer/runs/.
  status  Show the current job and each candidate's practice score. Add --watch
          to keep checking until the job finishes.
  apply   Download one candidate's files into src/agent/.agent_configs/<ID>/.

Nothing goes live here. Read every candidate, then use scripts/11-promote.sh to
turn the one you trust into v3 (v4 in the second round) and retest it on the
testing questions. The optimizer request is written by src/scripts/optimize-request.cs.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

phase="${1:-}"
if [[ -n "$phase" ]]; then shift; fi
from_label="v1"
candidate=""
watch=false
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --from-label) require_value "$@"; from_label="$2"; shift 2 ;;
    --candidate) require_value "$@"; candidate="$2"; shift 2 ;;
    --watch) watch=true; shift ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
if [[ "$phase" == "--help" || "$phase" == "-h" || -z "$phase" ]]; then usage; exit 0; fi
case "$phase" in submit|status|apply) ;; *) fail 2 "Unknown phase: $phase" ;; esac
case "$phase" in
  submit) label_key "$from_label" >/dev/null ;;
  apply) [[ -n "$candidate" ]] || fail 2 'Pass --candidate <ID> from the status output.' ;;
esac

# azd ai agent optimize writes the job's starting point into src/agent/.agent_configs/baseline (submit and apply) and
# the candidate into its own folder (apply). Every version deploys from its own folder, so keep a copy of them all
# first and put back any folder that changed.
save_agent_configs() {
  rm -rf "$1"
  cp -R src/agent/.agent_configs "$1"
}

# restore_agent_configs SAVED [EXCEPT]
restore_agent_configs() {
  local saved name
  for saved in "$1"/*/; do
    saved="${saved%/}"
    [[ -d "$saved" ]] || continue
    name="$(basename "$saved")"
    [[ "$name" != "${2:-}" ]] || continue
    if ! diff -rq "$saved" "src/agent/.agent_configs/$name" >/dev/null 2>&1; then
      rm -rf "src/agent/.agent_configs/$name"
      cp -R "$saved" "src/agent/.agent_configs/$name"
      printf 'Kept .agent_configs/%s as it was; azd rewrote it, and every version deploys from its own folder.\n' "$name"
    fi
  done
}

use_environment "$environment_arg"
state_dir="$state_root/optimizer"
mkdir -p "$state_dir"
operation_id_file="$state_dir/operation-id.txt"

case "$phase" in
  submit)
    if [[ -s "$operation_id_file" ]]; then
      previous_id="$(cat "$operation_id_file")"
      previous_label="$(cat "$state_dir/from-label.txt" 2>/dev/null || printf v1)"
      if [[ "$previous_label" == "$from_label" ]]; then
        printf 'Reusing optimizer job %s from %s. Check it with: bash scripts/10-optimize.sh status\n' "$previous_id" "$previous_label"
        exit 0
      fi
      # A new round from another version: keep the previous job's files, then start a new job.
      archive="$state_dir/runs/$previous_id"
      mkdir -p "$archive"
      for file in operation-id.txt from-label.txt submit.log status.json; do
        [[ ! -e "$state_dir/$file" ]] || mv "$state_dir/$file" "$archive/$file"
      done
      printf 'Kept optimizer job %s (from %s) in %s.\n' "$previous_id" "$previous_label" "$archive"
    fi
    label_info="$(contoso_app config-info label "$from_label" --query version,model,config)"
    {
      read -r version || true
      read -r model || true
      read -r agent_config || true
    } <<<"$label_info"
    [[ -n "$version" ]] || fail 9 "$from_label has not been built yet in $environment_name."
    # Use the request schema, not the removed agent eval.yaml schema.
    contoso_app optimize-request --version "$version" --model "$model" --config "$agent_config" >/dev/null
    log="$state_dir/submit.log"
    recorded_version="$(env_value AGENT_CONTOSO_TRAVEL_VERSION)"
    save_agent_configs "$state_dir/agent_configs.before-submit"
    restore_local_state() {
      restore_agent_configs "$state_dir/agent_configs.before-submit"
      azd env set AGENT_CONTOSO_TRAVEL_VERSION "$recorded_version" >/dev/null
    }
    trap restore_local_state EXIT
    azd env set AGENT_CONTOSO_TRAVEL_VERSION "$version" >/dev/null
    printf 'Starting the optimizer from %s (contoso-travel version %s, model %s)...\n' "$from_label" "$version" "$model"
    (cd src/agent && azd ai agent optimize --agent contoso-travel \
      --config .eval-practice/request.yaml \
      --no-wait --no-prompt) 2>&1 | tee "$log"
    operation_id="$(grep -Eo 'opt_[A-Za-z0-9_-]+' "$log" | tail -1 || true)"
    [[ -n "$operation_id" ]] || fail 8 "No optimizer job ID returned; read $log."
    printf '%s\n' "$operation_id" > "$operation_id_file"
    printf '%s\n' "$from_label" > "$state_dir/from-label.txt"
    printf 'Optimizer job started: %s\nCheck it with: bash scripts/10-optimize.sh status\n' "$operation_id"
    ;;

  status)
    [[ -s "$operation_id_file" ]] || fail 9 'Run submit first.'
    operation_id="$(cat "$operation_id_file")"
    # Passing --project-endpoint returns an empty result; azd resolves the project itself.
    watch_flag=()
    [[ "$watch" != true ]] || watch_flag=(--watch)
    (cd src/agent && azd ai agent optimize status "$operation_id" ${watch_flag[@]+"${watch_flag[@]}"} --no-prompt)
    (cd src/agent && azd ai agent optimize status "$operation_id" --output json --no-prompt) > "$state_dir/status.json"
    printf '\nFull details saved to %s/status.json\n' "$state_dir"
    printf 'Read every candidate before choosing one. A higher practice score is a hint, not proof.\n'
    printf 'Download one with: bash scripts/10-optimize.sh apply --candidate <ID>\n'
    ;;

  apply)
    cp azure.yaml "$state_dir/azure.yaml.before-apply"
    save_agent_configs "$state_dir/agent_configs.before-apply"
    (cd src/agent && azd ai agent optimize apply --agent contoso-travel --candidate "$candidate" --no-prompt)
    if ! cmp -s azure.yaml "$state_dir/azure.yaml.before-apply"; then
      cp "$state_dir/azure.yaml.before-apply" azure.yaml
      printf 'Kept azure.yaml unchanged; versions pick their config through CONTOSO_CONFIGURATION.\n'
    fi
    restore_agent_configs "$state_dir/agent_configs.before-apply" "$candidate"
    [[ -s "src/agent/.agent_configs/$candidate/metadata.yaml" ]] || fail 10 "Candidate files did not arrive in src/agent/.agent_configs/$candidate/."
    # 11-promote deploy keeps the toolset of the version this job started from.
    mkdir -p "$state_dir/candidates"
    cat "$state_dir/from-label.txt" 2>/dev/null > "$state_dir/candidates/$candidate.from-label" || printf 'v1\n' > "$state_dir/candidates/$candidate.from-label"
    promote_label=v3
    [[ -z "$(version_for v3)" ]] || promote_label=v4
    printf 'Candidate files: src/agent/.agent_configs/%s/\n' "$candidate"
    printf 'Compare its instructions.md with the instructions of the version it started from, then run:\n'
    printf '  bash scripts/11-promote.sh deploy --candidate %s --label %s\n' "$candidate" "$promote_label"
    ;;
esac
