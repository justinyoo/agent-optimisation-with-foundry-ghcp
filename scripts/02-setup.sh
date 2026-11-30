#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Provision and deploy a reproducible Contoso Travel session environment.

Usage: bash scripts/02-setup.sh [--subscription NAME_OR_ID] [--location REGION] [--suffix NNNNNN] [--yes]

The command validates the repository, signs you in only if needed, proposes the
active Azure subscription and eastus2 as defaults, runs preflight, and creates
the azd environment contoso-travel-NNNNNN with a random suffix. azd up then
builds the complete environment in resource group rg-contoso-travel-NNNNNN: all
five model deployments, monitoring, Hosted Agent v1, and the portal.

--suffix NNNNNN resumes that environment and keeps its subscription and region.
Once v1 is recorded, setup runs azd provision and azd deploy web instead of
azd up, so it never creates a second agent version (running azd up yourself
always does). Flags and CONTOSO_SUBSCRIPTION/CONTOSO_LOCATION override the
defaults. Use --yes to accept the resolved values without an interactive
confirmation. The full log is saved to .azure/<environment>/setup.log.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

subscription="${CONTOSO_SUBSCRIPTION:-}"
location="${CONTOSO_LOCATION:-}"
suffix=""
assume_yes=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --subscription) require_value "$@"; subscription="$2"; shift 2 ;;
    --location) require_value "$@"; location="$2"; shift 2 ;;
    --suffix) require_value "$@"; suffix="$2"; shift 2 ;;
    --yes|-y) assume_yes=true; shift ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
if [[ -n "$suffix" && ! "$suffix" =~ ^[0-9]{6}$ ]]; then
  fail 3 'Suffix must contain exactly six digits.'
fi

total_steps=5
current_step=0
environment_name=""
# Steps log here until the environment exists, then to .azure/<environment>/setup.log. A failure before that
# shows the last lines of the log, and the pending log goes away on exit, like the old temporary log.
mkdir -p .azure
pending_log=".azure/setup-$$.log"
setup_log="$pending_log"
: >"$setup_log"
cleanup() {
  rm -f "$pending_log"
}
trap cleanup EXIT

step_failed() {
  if [[ "$setup_log" != "$pending_log" ]]; then
    printf '  Full log: %s\n' "$setup_log" >&2
  fi
  if [[ -n "$environment_name" && -d ".azure/$environment_name" ]]; then
    printf '  Resume: bash scripts/02-setup.sh --suffix %s\n' "${environment_name##*-}" >&2
  fi
  exit "$1"
}

# Run one step with its output in the log only, and show the last lines if it fails.
# Step functions run with errexit off, so they end with || return after each command.
run_step() {
  local label="$1" status
  shift
  current_step=$((current_step + 1))
  printf '[%d/%d] %s...\n' "$current_step" "$total_steps" "$label"
  if "$@" >>"$setup_log" 2>&1; then
    printf '  Ready.\n'
    return 0
  else
    status=$?
  fi
  printf '  Failed. Last output:\n' >&2
  tail -n 40 "$setup_log" >&2
  step_failed "$status"
}

# Run one long step with its output on screen and in the log: azd up takes several minutes.
run_visible_step() {
  local label="$1" status
  shift
  current_step=$((current_step + 1))
  printf '[%d/%d] %s...\n' "$current_step" "$total_steps" "$label"
  if "$@" 2>&1 | tee -a "$setup_log"; then
    printf '  Ready.\n'
    return 0
  else
    status=$?
  fi
  printf '  Failed.\n' >&2
  step_failed "$status"
}

run_step 'Validating the local environment' bash scripts/01-validate.sh

if ! az account show >/dev/null 2>&1; then
  printf 'Signing in to Azure CLI...\n'
  az login --use-device-code
fi
if ! azd auth login --check-status >/dev/null 2>&1; then
  printf 'Signing in to Azure Developer CLI...\n'
  azd auth login
fi

# A resumed environment keeps its subscription and region; flags may only repeat them.
stored_subscription=""
stored_location=""
if [[ -n "$suffix" ]]; then
  environment_name="contoso-travel-$suffix"
  if [[ -d ".azure/$environment_name" ]]; then
    stored_subscription="$(env_value AZURE_SUBSCRIPTION_ID "$environment_name")"
    stored_location="$(env_value AZURE_LOCATION "$environment_name")"
  fi
fi
lower() {
  printf '%s' "$1" | tr '[:upper:]' '[:lower:]'
}
if [[ -n "$stored_subscription" && -n "$subscription" ]]; then
  requested_subscription="$(az account show --subscription "$subscription" --query id -o tsv)" \
    || fail 3 "Cannot use subscription $subscription."
  [[ "$(lower "$requested_subscription")" == "$(lower "$stored_subscription")" ]] \
    || fail 3 "$environment_name uses subscription $stored_subscription, not $subscription. Resume without --subscription, or start a new environment."
fi
if [[ -n "$stored_location" && -n "$location" && "$(lower "$location")" != "$(lower "$stored_location")" ]]; then
  fail 3 "$environment_name is in $stored_location, not $location. Resume without --location, or start a new environment."
fi
subscription="${subscription:-$stored_subscription}"
location="${location:-$stored_location}"
# The active subscription's ID, not its name: several subscriptions can share a name.
[[ -n "$subscription" ]] || subscription="$(az account show --query id -o tsv)"
[[ -n "$location" ]] || location=eastus2

if [[ "$assume_yes" != true ]]; then
  if [[ ! -t 0 ]]; then
    fail 2 'Interactive confirmation requires a terminal. Pass --yes to use the resolved target.'
  fi
  if [[ -n "$stored_subscription" && -n "$stored_location" ]]; then
    printf '\nResuming %s in its subscription and region.\n' "$environment_name"
  else
    printf '\nAzure target (press Enter to keep each default):\n'
    read -r -p "  Subscription [$subscription]: " response
    subscription="${response:-$subscription}"
    read -r -p "  Location [$location]: " response
    location="${response:-$location}"
  fi
  printf '  Subscription: %s\n  Location: %s\n' "$subscription" "$location"
  read -r -p 'Run preflight and create billable Azure resources? [y/N] ' response
  if [[ ! "$response" =~ ^[Yy]$ ]]; then
    printf 'Setup cancelled before resource creation.\n'
    exit 0
  fi
else
  printf 'Azure target: %s in %s\n' "$subscription" "$location"
fi
location="$(lower "$location")"

run_step 'Checking Azure capacity and prerequisites' \
  bash scripts/preflight.sh --subscription "$subscription" --location "$location"

subscription_id="$(az account show --subscription "$subscription" --query id -o tsv)"
az account set --subscription "$subscription_id"
if [[ -z "$environment_name" ]]; then
  while true; do
    suffix="$(printf '%06d' $(( (RANDOM * 32768 + RANDOM) % 1000000 )))"
    [[ -e ".azure/contoso-travel-$suffix" ]] || break
  done
  environment_name="contoso-travel-$suffix"
fi

configure_environment() {
  if [[ -d ".azure/$environment_name" ]]; then
    azd env select "$environment_name" || return
  else
    azd env new "$environment_name" --subscription "$subscription_id" --location "$location" --no-prompt || return
  fi
  azd env set AZURE_SUBSCRIPTION_ID "$subscription_id" || return
  azd env set AZURE_LOCATION "$location"
}

run_step "Configuring environment $environment_name" configure_environment
mv "$setup_log" ".azure/$environment_name/setup.log"
setup_log=".azure/$environment_name/setup.log"

# azd up creates a new agent version on every run, so an environment that recorded v1 only updates
# the infrastructure and the portal. The postup hook checks the deployment after azd up; run it here too.
update_environment() {
  azd provision --no-prompt || return
  azd deploy web --no-prompt || return
  azd hooks run postup --no-prompt
}

v1_version="$(env_value CONTOSO_VERSION_V1)"
if [[ -n "$v1_version" ]]; then
  run_visible_step "Updating the infrastructure and the portal; v1 stays version $v1_version" update_environment
else
  run_visible_step 'Provisioning Azure and deploying Hosted Agent v1 and the portal (azd up)' azd up --no-prompt
fi

verify_environment() {
  local actual_group provisioning_state
  actual_group="$(env_value AZURE_RESOURCE_GROUP)"
  if [[ "$actual_group" != "rg-$environment_name" ]]; then
    printf 'Expected resource group %s, azd reports %s.\n' "rg-$environment_name" "${actual_group:-none}" >&2
    return 5
  fi
  provisioning_state="$(az group show --name "$actual_group" --subscription "$subscription_id" \
    --query properties.provisioningState -o tsv)" || return
  if [[ "$provisioning_state" != Succeeded ]]; then
    printf 'Resource group provisioning state is %s.\n' "$provisioning_state" >&2
    return 6
  fi
  if [[ -z "$(env_value CONTOSO_VERSION_V1)" ]]; then
    printf 'v1 is not recorded. Record it with: azd hooks run postdeploy --service contoso-travel\n' >&2
    return 7
  fi
}

run_step 'Verifying the deployed environment' verify_environment

printf '\nContoso Travel environment ready.\n'
printf 'Environment:      %s\n' "$environment_name"
printf 'Resource group:   %s\n' "rg-$environment_name"
printf 'Agent v1:         contoso-travel version %s\n' "$(env_value CONTOSO_VERSION_V1)"
printf 'Web URL:          %s\n' "$(env_value WEB_URL)"
printf 'Setup log:        %s\n' "$setup_log"
printf 'Next:             bash scripts/03-check.sh\n'
printf 'Teardown command: bash scripts/12-teardown.sh --environment %s\n' "$environment_name"