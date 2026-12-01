#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Build v2: the same agent and instructions, but Model Router picks the model.

Usage: bash scripts/08-model-router.sh [--mode balanced|quality] [--activate] [--environment contoso-travel-NNNNNN]

--mode balanced (default) builds v2 on the model-router deployment that
bash scripts/02-setup.sh created (Balanced routing: cheapest model within a small
quality band).

--mode quality builds v2-quality: it creates or reuses a second deployment,
model-router-quality, whose routing mode is Quality (strongest model for each
prompt, regardless of cost), then creates one agent version that uses it.

Each mode creates one new agent version and smoke-tests it. The portal keeps
using whatever version it used before unless you pass --activate. Running it
again reuses the recorded version.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

mode="balanced"
activate=false
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --mode) require_value "$@"; mode="$2"; shift 2 ;;
    --activate) activate=true; shift ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
case "$mode" in
  balanced) label="v2"; deployment="model-router" ;;
  quality) label="v2-quality"; deployment="model-router-quality" ;;
  *) fail 2 "Unknown mode $mode. Use balanced or quality." ;;
esac

use_environment "$environment_arg"
v1_version="$(version_for v1)"
[[ -n "$v1_version" ]] || fail 9 'v1 is not recorded. Run bash scripts/02-setup.sh first.'

# Model Router's routing mode belongs to its deployment, so Quality routing needs a second deployment.
ensure_quality_router() {
  local account url state body_file
  account="$(env_value AZURE_AI_ACCOUNT_NAME)"
  [[ -n "$account" ]] || fail 3 "AZURE_AI_ACCOUNT_NAME is not set in $environment_name."
  url="https://management.azure.com/subscriptions/$subscription_id/resourceGroups/$resource_group/providers/Microsoft.CognitiveServices/accounts/$account/deployments/$deployment?api-version=2026-07-01"
  state="$(az rest --method get --url "$url" --query 'properties.routing.mode' -o tsv 2>/dev/null || true)"
  if [[ "$(printf '%s' "$state" | tr '[:upper:]' '[:lower:]')" == quality ]]; then
    printf 'Reusing %s (routing mode: quality).\n' "$deployment"
    return
  fi
  printf 'Creating %s with routing mode quality...\n' "$deployment"
  # The body goes in a file, as in the PowerShell twin: az.cmd on Windows mangles JSON passed as an argument.
  body_file="$state_root/$deployment.json"
  cat >"$body_file" <<'JSON'
{
  "sku": {"name": "GlobalStandard", "capacity": 300},
  "properties": {
    "model": {"format": "OpenAI", "name": "model-router", "version": "2025-11-18"},
    "routing": {"mode": "quality"}
  }
}
JSON
  az rest --method put --url "$url" -o none --body "@$body_file"
  printf 'Created. Routing mode changes can take up to 5 minutes to take effect.\n'
}

version="$(version_for "$label")"
if [[ -n "$version" ]]; then
  printf 'Reusing %s (contoso-travel version %s).\n' "$label" "$version"
else
  if [[ "$mode" == quality ]]; then
    ensure_quality_router
  fi
  previous_live="$(live_version)"
  # One change from v1: the model. The instructions and the toolset stay v1's.
  toolset="$(toolset_for v1)"
  deploy_new_version "$deployment" "$deployment" "$toolset"
  version="$new_version"
  remember_version "$label" "$version" "$deployment" "$deployment" "$toolset"
  if [[ "$activate" != true ]]; then
    go_live "$previous_live"
  fi
fi

if [[ "$activate" == true ]]; then
  go_live "$version"
fi
smoke_test "$version"
printf 'Next: bash scripts/07-score.sh run --label %s\n' "$label"
