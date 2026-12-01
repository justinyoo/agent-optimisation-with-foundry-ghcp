#!/usr/bin/env bash
# azd postdeploy hook of the contoso-travel service (azure.yaml). Runs after every deploy of the hosted agent (azd up,
# azd deploy contoso-travel, and the session steps that build new versions), without prompts:
#   1. when no v1 is recorded yet, records the deployed version as label v1: CONTOSO_VERSION_V1, CONTOSO_MODEL_V1 (the
#      model of its configuration), CONTOSO_CONFIG_V1 (CONTOSO_CONFIGURATION, baseline when unset), and
#      CONTOSO_TOOLSET_V1 (CONTOSO_TOOLSET, 1 when unset). Later deploys
#      never change v1;
#   2. gives the hosted agent's identity Monitoring Reader on Application Insights, by role name, so Agent Insights can
#      correlate the agent's monitoring evidence. The identity exists only after the first deploy, which is why a hook
#      assigns it instead of Bicep. Assigning a role the identity already has succeeds.
# Rerun it without a new agent version: azd hooks run postdeploy --service contoso-travel
# The hook never calls scripts/ and finds the repository from its own location (azd runs it in src/agent).
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_NOLOGO=1
app() {
  local name="$1"
  shift
  dotnet run --file "$repo_root/src/scripts/$name.cs" -- "$@"
}

environment_name="${AZURE_ENV_NAME:-}"
subscription_id="${AZURE_SUBSCRIPTION_ID:-}"
insights_id="${AZURE_APPLICATION_INSIGHTS_RESOURCE_ID:-}"
if [[ -z "$environment_name" || -z "$subscription_id" || -z "$insights_id" ]]; then
  printf 'AZURE_ENV_NAME, AZURE_SUBSCRIPTION_ID, and AZURE_APPLICATION_INSIGHTS_RESOURCE_ID must be set. Provision first: azd provision\n' >&2
  exit 2
fi

v1_version="$(app config-info label v1 --query version)"
principal_id="${AGENT_CONTOSO_TRAVEL_INSTANCE_IDENTITY_PRINCIPAL_ID:-}"
latest_version=""
if [[ -z "$v1_version" || -z "$principal_id" ]]; then
  agent_status="$(app agent-status --query latest_version,instance_principal_id)"
  latest_version="$(printf '%s\n' "$agent_status" | sed -n 1p)"
  [[ -n "$principal_id" ]] || principal_id="$(printf '%s\n' "$agent_status" | sed -n 2p)"
fi

if [[ -n "$v1_version" ]]; then
  printf 'v1 stays contoso-travel version %s.\n' "$v1_version"
else
  if [[ -z "$latest_version" ]]; then
    printf 'contoso-travel has no version to record as v1. Deploy it again: azd deploy contoso-travel\n' >&2
    exit 1
  fi
  configuration="${CONTOSO_CONFIGURATION:-baseline}"
  toolset="${CONTOSO_TOOLSET:-1}"
  model="$(app config-info config "$configuration" --query model)"
  [[ -n "$model" ]] || model="${AZURE_AI_MODEL_DEPLOYMENT_NAME:-}"
  azd env set CONTOSO_VERSION_V1 "$latest_version" --environment "$environment_name" >/dev/null
  azd env set CONTOSO_MODEL_V1 "$model" --environment "$environment_name" >/dev/null
  azd env set CONTOSO_CONFIG_V1 "$configuration" --environment "$environment_name" >/dev/null
  azd env set CONTOSO_TOOLSET_V1 "$toolset" --environment "$environment_name" >/dev/null
  printf 'Recorded v1 as contoso-travel version %s (%s, config %s, toolset %s).\n' "$latest_version" "$model" "$configuration" "$toolset"
fi

if [[ -z "$principal_id" ]]; then
  printf 'contoso-travel reports no instance identity, so it cannot get Monitoring Reader. Check it with: azd ai agent show\n' >&2
  exit 1
fi
if output="$(az role assignment create --role 'Monitoring Reader' \
  --assignee-object-id "$principal_id" --assignee-principal-type ServicePrincipal \
  --scope "$insights_id" --subscription "$subscription_id" --only-show-errors -o none 2>&1)"; then
  printf 'The hosted agent identity has Monitoring Reader on %s.\n' "${insights_id##*/}"
else
  status=$?
  case "$output" in
    *RoleAssignmentExists* | *"already exists"*)
      printf 'The hosted agent identity already has Monitoring Reader on %s.\n' "${insights_id##*/}"
      ;;
    *)
      printf '%s\n' "$output" >&2
      printf 'Could not give the hosted agent identity Monitoring Reader on %s. Fix the error above, then run: azd hooks run postdeploy --service contoso-travel\n' "${insights_id##*/}" >&2
      exit "$status"
      ;;
  esac
fi
