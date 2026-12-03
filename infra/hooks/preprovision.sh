#!/usr/bin/env bash
# azd preprovision hook (azure.yaml). Runs before every azd provision and azd up, without prompts:
#   1. refuses azd environments that setup did not generate: main.bicep names the resource group rg-<environment>,
#      so contoso-travel-NNNNNN keeps provisioning inside rg-contoso-travel-NNNNNN;
#   2. checks the region's model catalog and quota, and that a subscription that runs on credits builds the images
#      locally, with src/scripts/preflight.cs, and keeps the full report in .azure/<environment>/preflight.json;
#   3. records CONTOSO_CONFIGURATION (baseline when unset) and its CONTOSO_INSTRUCTION_SHA from
#      src/scripts/config-info.cs; the portal settings (main.parameters.json) and the agent (azure.yaml) read both.
#      Records CONTOSO_TOOLSET 1 (the original tools) when unset; the agent reads it too.
# azd reloads the environment after the hook, so this provision already uses the recorded values. The hook never
# calls scripts/ and finds the repository from its own location, whatever the working directory.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_NOLOGO=1
app() {
  local name="$1"
  shift
  dotnet run --file "$repo_root/src/scripts/$name.cs" -- "$@"
}

environment_name="${AZURE_ENV_NAME:-}"
if [[ ! "$environment_name" =~ ^contoso-travel-[0-9]{6}$ ]]; then
  printf 'Refusing to provision azd environment "%s": session environments are named contoso-travel-NNNNNN.\n' "$environment_name" >&2
  printf 'Create one with: bash scripts/02-setup.sh\n' >&2
  exit 3
fi
if [[ -z "${AZURE_SUBSCRIPTION_ID:-}" || -z "${AZURE_LOCATION:-}" ]]; then
  printf 'Set the subscription and region of %s first:\n' "$environment_name" >&2
  printf '  azd env set AZURE_SUBSCRIPTION_ID <subscription-id>\n  azd env set AZURE_LOCATION eastus2\n' >&2
  exit 2
fi

status=0
app preflight --subscription "$AZURE_SUBSCRIPTION_ID" --location "$AZURE_LOCATION" \
  --output "$repo_root/.azure/$environment_name/preflight.json" >/dev/null || status=$?
if (( status != 0 )); then
  printf 'Preflight stopped provisioning (exit code %d). Fix the problems above or choose another region, then provision again.\n' "$status" >&2
  exit "$status"
fi

configuration="${CONTOSO_CONFIGURATION:-}"
if [[ -z "$configuration" ]]; then
  configuration=baseline
  azd env set CONTOSO_CONFIGURATION "$configuration" --environment "$environment_name" >/dev/null
fi
instruction_sha="$(app config-info config "$configuration" --query instruction_sha)"
if [[ -z "$instruction_sha" ]]; then
  printf 'CONTOSO_CONFIGURATION names %s, but src/agent/.agent_configs/%s does not exist.\n' "$configuration" "$configuration" >&2
  exit 6
fi
azd env set CONTOSO_INSTRUCTION_SHA "$instruction_sha" --environment "$environment_name" >/dev/null
printf 'Configuration %s has instruction SHA %s.\n' "$configuration" "${instruction_sha:0:12}"
if [[ -z "${CONTOSO_TOOLSET:-}" ]]; then
  azd env set CONTOSO_TOOLSET 1 --environment "$environment_name" >/dev/null
  printf 'v1 starts with toolset 1, the original tools.\n'
fi
