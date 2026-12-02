#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Turn a reviewed optimizer candidate into v3 (or v4 after a second round), try it
on Model Router or with the fixed tools, or choose which version goes live.

Usage:
  bash scripts/11-promote.sh deploy --candidate ID [--label v3|v4] [--environment contoso-travel-NNNNNN]
  bash scripts/11-promote.sh router [--environment contoso-travel-NNNNNN]
  bash scripts/11-promote.sh tools [--environment contoso-travel-NNNNNN]
  bash scripts/11-promote.sh go-live --label v1|v2|v2-quality|v2-alt|v3|v3-router|v3-student|v3-tools|v3-tools-student|v4 [--environment contoso-travel-NNNNNN]

deploy   Creates one new agent version from src/agent/.agent_configs/<ID>/
         (downloaded by bash scripts/10-optimize.sh apply) and records it as v3,
         or as v4 with --label v4 for a candidate of the second optimizer round.
         It keeps the toolset of the version the optimizer started from. The
         portal keeps its current version. Retest it with:
         bash scripts/07-score.sh run --label v3 (or v4)
router   Optional, after v3. Runs v3's exact instructions on Model Router
         (Balanced) and records it as v3-router. One change from v3: the model,
         so it refuses a v3 that already runs on Model Router.
         Retest it with: bash scripts/07-score.sh run --label v3-router
tools    After v3. Deploys v3's instructions and model with toolset 2, the
         fixed tools in src/agent/ContosoTravel.Agent.Tools/, and records it as
         v3-tools. One change from v3: the tools.
         Retest it with: bash scripts/07-score.sh run --label v3-tools
go-live  Points the portal and default endpoint at the chosen version. Only do
         this after comparing scores. Older versions stay available, so you can
         switch back the same way.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

phase="${1:-}"
[[ -z "$phase" ]] || shift
candidate=""
label=""
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --candidate) require_value "$@"; candidate="$2"; shift 2 ;;
    --label) require_value "$@"; label="$2"; shift 2 ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
case "$phase" in deploy|router|tools|go-live) ;; ""|--help|-h) usage; exit 0 ;; *) fail 2 "Unknown phase $phase." ;; esac
case "$phase" in
  deploy)
    [[ -n "$candidate" ]] || fail 2 'Pass --candidate <ID>.'
    label="${label:-v3}"
    [[ "$label" == v3 || "$label" == v4 ]] || fail 2 "deploy records a candidate as v3 or v4; got $label."
    ;;
  go-live)
    [[ -n "$label" ]] || fail 2 'Pass --label v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, v3-tools-student, or v4.'
    label_key "$label" >/dev/null
    ;;
esac

use_environment "$environment_arg"

# Set recorded_version, recorded_model, recorded_config, recorded_instruction_name, and recorded_toolset from what the
# azd environment recorded for a label.
read_recorded() {
  local values
  values="$(contoso_app config-info label "$1" --query version,model,config,instruction_name,toolset)" || exit
  recorded_toolset=""
  {
    read -r recorded_version || true
    read -r recorded_model || true
    read -r recorded_config || true
    read -r recorded_instruction_name || true
    read -r recorded_toolset || true
  } <<<"$values"
  recorded_toolset="${recorded_toolset:-1}"
}

case "$phase" in
  deploy)
    candidate_dir="src/agent/.agent_configs/$candidate"
    [[ -s "$candidate_dir/metadata.yaml" ]] || fail 6 "Run scripts/10-optimize.sh apply --candidate $candidate first."
    model="$(contoso_app config-info config "$candidate" --query model)"
    [[ -n "$model" ]] || fail 6 "$candidate_dir/metadata.yaml does not name a model."
    read_recorded "$label"
    if [[ -n "$recorded_version" && "$recorded_config" == "$candidate" ]]; then
      version="$recorded_version"
      printf 'Reusing %s (contoso-travel version %s).\n' "$label" "$version"
    elif [[ -n "$recorded_version" ]]; then
      hint=""
      [[ "$label" != v3 ]] || hint=" For a candidate of the second optimizer round, pass --label v4."
      fail 9 "$label is already contoso-travel version $recorded_version (config $recorded_config).$hint"
    else
      # A candidate changes only the instructions, so it keeps the tools of the version it started from.
      from_file="$state_root/optimizer/candidates/$candidate.from-label"
      from_label=v1
      [[ ! -s "$from_file" ]] || from_label="$(tr -d '\r\n' < "$from_file")"
      toolset="$(toolset_for "$from_label")"
      printf 'The candidate started from %s, so %s keeps toolset %s.\n' "$from_label" "$label" "$toolset"
      previous_live="$(live_version)"
      deploy_new_version "$model" "$candidate" "$toolset"
      version="$new_version"
      remember_version "$label" "$version" "$model" "$candidate" "$toolset"
      go_live "$previous_live"
    fi
    smoke_test "$version"
    printf 'Next: bash scripts/07-score.sh run --label %s, then bash scripts/07-score.sh compare\n' "$label"
    [[ "$label" != v3 ]] || printf 'Then: bash scripts/11-promote.sh tools (v3 instructions with the fixed tools)\n'
    ;;

  router)
    read_recorded v3
    [[ -n "$recorded_config" && -n "$recorded_version" ]] || fail 9 'Build v3 first: bash scripts/11-promote.sh deploy --candidate <ID>'
    [[ -n "$recorded_instruction_name" ]] || fail 6 "src/agent/.agent_configs/$recorded_config does not exist."
    router_config="$recorded_config-router"
    version="$(version_for v3-router)"
    if [[ -n "$version" ]]; then
      printf 'Reusing v3-router (contoso-travel version %s).\n' "$version"
    elif [[ "$recorded_model" == model-router ]]; then
      fail 9 'v3 already runs on Model Router, so the router step would change nothing. Compare v3 with the version it started from instead.'
    else
      mkdir -p "src/agent/.agent_configs/$router_config"
      printf 'model: model-router\ninstruction_file: ../%s/%s\n' "$recorded_config" "$recorded_instruction_name" \
        > "src/agent/.agent_configs/$router_config/metadata.yaml"
      previous_live="$(live_version)"
      deploy_new_version model-router "$router_config" "$recorded_toolset"
      version="$new_version"
      remember_version v3-router "$version" model-router "$router_config" "$recorded_toolset"
      go_live "$previous_live"
    fi
    smoke_test "$version"
    printf 'Next: bash scripts/07-score.sh run --label v3-router, then bash scripts/07-score.sh compare\n'
    ;;

  tools)
    read_recorded v3
    [[ -n "$recorded_config" && -n "$recorded_version" ]] || fail 9 'Build v3 first: bash scripts/11-promote.sh deploy --candidate <ID>'
    version="$(version_for v3-tools)"
    if [[ -n "$version" ]]; then
      printf 'Reusing v3-tools (contoso-travel version %s).\n' "$version"
    elif [[ "$recorded_toolset" == 2 ]]; then
      fail 9 'v3 already runs toolset 2, so the tools step would change nothing. Compare v3 with the version it started from instead.'
    else
      previous_live="$(live_version)"
      # Same config and model as v3; only the toolset changes.
      deploy_new_version "$recorded_model" "$recorded_config" 2
      version="$new_version"
      remember_version v3-tools "$version" "$recorded_model" "$recorded_config" 2
      go_live "$previous_live"
    fi
    smoke_test "$version"
    printf 'Next: bash scripts/07-score.sh run --label v3-tools, then bash scripts/07-score.sh compare\n'
    ;;

  go-live)
    version="$(version_for "$label")"
    [[ -n "$version" ]] || fail 9 "$label has not been built yet in $environment_name."
    go_live "$version"
    smoke_test "$version"
    printf 'Start a new conversation in the portal to see %s.\n' "$label"
    ;;
esac
