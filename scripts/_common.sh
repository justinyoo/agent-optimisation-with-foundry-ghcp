# Shared setup for the numbered session scripts. Source this file; do not run it.
# scripts/_common.ps1 is its PowerShell twin with the same helpers.
#
# Version labels used across the session:
#   v1      gpt-5.4 with the day-one instructions and toolset 1 (bash scripts/02-setup.sh)
#   v2      Model Router, Balanced mode (bash scripts/08-model-router.sh)
#   v2-quality  Model Router, Quality mode (bash scripts/08-model-router.sh --mode quality)
#   v2-alt  fine-tuned student (bash scripts/09-fine-tune.sh)
#   v3      reviewed optimizer candidate (bash scripts/11-promote.sh deploy)
#   v3-router  v3's instructions on Model Router, Balanced (bash scripts/11-promote.sh router)
#   v3-student  v3's instructions on a model fine-tuned from v3's answers (bash scripts/09-fine-tune.sh --teacher-label v3)
#   v3-tools  v3's instructions and model with toolset 2, the fixed tools (bash scripts/11-promote.sh tools)
#   v3-tools-student  v3-tools on a model fine-tuned from v3-tools' answers (bash scripts/09-fine-tune.sh --teacher-label v3-tools)
#   v4      reviewed candidate of a second optimizer round (bash scripts/11-promote.sh deploy --label v4)
# Each label maps to an immutable Hosted Agent version stored in the azd
# environment as CONTOSO_VERSION_<LABEL>, with CONTOSO_MODEL_<LABEL>,
# CONTOSO_CONFIG_<LABEL>, and CONTOSO_TOOLSET_<LABEL> alongside. The agent's
# postdeploy hook records v1.
#
# The logic lives in the .NET file-based apps under src/scripts; contoso_app runs
# one, and the helpers below only call them in order.

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"
export AZURE_DEV_USER_AGENT=microsoft_foundry_skill
# The apps' stdout carries their results, so keep the SDK's first-run banner out of it.
export DOTNET_NOLOGO=1
smoke_prompt='For employee EMP-001, state the applicable booking lead-time policy and cite the rule ID. Do not prepare or submit an itinerary.'

fail() {
  local status="$1"
  shift
  printf '%s\n' "$*" >&2
  exit "$status"
}

# In an argument loop, stop with exit code 2 when an option has no value: require_value "$@"
require_value() {
  [[ $# -ge 2 && "$2" != --* ]] || fail 2 "Missing value for $1. Run with --help to see the options."
}

# Run src/scripts/<name>.cs. It prints one JSON line on stdout, or with --query the
# named fields one per line, and explains itself on stderr.
contoso_app() {
  local name="$1"
  shift
  dotnet run --file "$repo_root/src/scripts/$name.cs" -- "$@"
}

# azd prints "key not found" on stdout, so keep the output only when the lookup succeeds.
# Pass an environment name as the second argument to read that environment instead of the selected one.
env_value() {
  local value
  if [[ $# -ge 2 ]]; then
    value="$(azd env get-value "$1" --environment "$2" --no-prompt 2>/dev/null)" || return 0
  else
    value="$(azd env get-value "$1" --no-prompt 2>/dev/null)" || return 0
  fi
  printf '%s' "$value"
}

# Setup generates contoso-travel-NNNNNN environments, and main.bicep names their
# resource groups rg-<environment>. Every other name is refused.
is_session_environment() {
  [[ "$1" =~ ^contoso-travel-[0-9]{6}$ ]]
}

is_session_resource_group() {
  [[ "$1" =~ ^rg-contoso-travel-[0-9]{6}$ ]]
}

# Select the session environment and stop early if anything looks unsafe.
# Sets environment_name, resource_group, subscription_id, project_endpoint, and state_root.
use_environment() {
  local requested="${1:-}" command_name
  for command_name in az azd dotnet; do
    command -v "$command_name" >/dev/null 2>&1 || fail 4 "Missing command $command_name. Rebuild the dev container."
  done
  az account show >/dev/null 2>&1 || fail 4 'Sign in first: az login --use-device-code'
  azd auth login --check-status >/dev/null 2>&1 || fail 4 'Sign in first: azd auth login'
  if [[ -n "$requested" ]]; then
    is_session_environment "$requested" || fail 3 'Environment must match contoso-travel-NNNNNN.'
    # azd reports a missing environment on stdout, so say it here.
    azd env select "$requested" --no-prompt >/dev/null 2>&1 \
      || fail 3 "azd environment $requested does not exist here. Create it with: bash scripts/02-setup.sh"
  fi
  environment_name="$(env_value AZURE_ENV_NAME)"
  is_session_environment "$environment_name" \
    || fail 3 "The selected azd environment (${environment_name:-none}) is not a session environment. Run bash scripts/02-setup.sh or pass --environment contoso-travel-NNNNNN."
  resource_group="$(env_value AZURE_RESOURCE_GROUP)"
  is_session_resource_group "$resource_group" \
    || fail 8 "Resource group ${resource_group:-(not provisioned yet)} is not a generated rg-contoso-travel-NNNNNN group."
  subscription_id="$(env_value AZURE_SUBSCRIPTION_ID)"
  [[ -n "$subscription_id" ]] || fail 3 "AZURE_SUBSCRIPTION_ID is not set in $environment_name."
  az account set --subscription "$subscription_id" \
    || fail 4 "Cannot select subscription $subscription_id. Sign in with an account that can use it: az login --use-device-code"
  project_endpoint="$(env_value FOUNDRY_PROJECT_ENDPOINT)"
  state_root=".azure/$environment_name"
  mkdir -p "$state_root"
}

# The environment-value key of a label (v3-tools is V3_TOOLS); unknown labels stop the script with exit code 2.
label_key() {
  contoso_app config-info label "$1" --query key
}

# Print the agent version recorded for a label, or nothing if it is not built yet.
version_for() {
  contoso_app config-info label "$1" --query version
}

# Print the toolset (1 or 2) a label was built with; 1 for a label that recorded none.
toolset_for() {
  local value
  value="$(contoso_app config-info label "$1" --query toolset)" || exit
  printf '%s' "${value:-1}"
}

# remember_version LABEL VERSION MODEL CONFIG TOOLSET
remember_version() {
  local key
  [[ "${5:-}" == 1 || "${5:-}" == 2 ]] || fail 2 "remember_version needs toolset 1 or 2; got '${5:-}'."
  key="$(label_key "$1")" || exit
  azd env set "CONTOSO_VERSION_$key" "$2" >/dev/null
  azd env set "CONTOSO_MODEL_$key" "$3" >/dev/null
  azd env set "CONTOSO_CONFIG_$key" "$4" >/dev/null
  azd env set "CONTOSO_TOOLSET_$key" "$5" >/dev/null
  printf 'Recorded %s as contoso-travel version %s (%s, config %s, toolset %s).\n' "$1" "$2" "$3" "$4" "$5"
}

# Print the version currently answering the portal and the default endpoint.
live_version() {
  local value
  value="$(contoso_app agent-status --query live_version)" || exit
  [[ "$value" =~ ^[0-9]+$ ]] || value="$(version_for v1)"
  printf '%s' "$value"
}

go_live() {
  contoso_app switch-agent-version --version "$1" --apply >/dev/null || exit
  printf 'The portal now uses contoso-travel version %s.\n' "$1"
}

# deploy_new_version MODEL CONFIG TOOLSET: deploy one new immutable version and set new_version to it.
# The instruction SHA comes from the config folder. Leaves the live version unchanged unless the caller activates it
# afterwards.
deploy_new_version() {
  local model="$1" config="$2" toolset="${3:-}"
  local instruction_sha previous_model previous_config previous_sha previous_toolset status=0
  [[ "$toolset" == 1 || "$toolset" == 2 ]] || fail 2 "deploy_new_version needs toolset 1 or 2; got '$toolset'."
  instruction_sha="$(contoso_app config-info config "$config" --query instruction_sha)" || exit
  [[ -n "$instruction_sha" ]] || fail 6 "src/agent/.agent_configs/$config does not exist."
  previous_model="$(env_value AZURE_AI_MODEL_DEPLOYMENT_NAME)"
  previous_config="$(env_value CONTOSO_CONFIGURATION)"
  previous_sha="$(env_value CONTOSO_INSTRUCTION_SHA)"
  previous_toolset="$(env_value CONTOSO_TOOLSET)"
  azd env set AZURE_AI_MODEL_DEPLOYMENT_NAME "$model" >/dev/null
  azd env set CONTOSO_CONFIGURATION "$config" >/dev/null
  azd env set CONTOSO_INSTRUCTION_SHA "$instruction_sha" >/dev/null
  azd env set CONTOSO_TOOLSET "$toolset" >/dev/null
  azd deploy contoso-travel --no-prompt || status=$?
  new_version="$(env_value AGENT_CONTOSO_TRAVEL_VERSION)"
  azd env set AZURE_AI_MODEL_DEPLOYMENT_NAME "$previous_model" >/dev/null
  azd env set CONTOSO_CONFIGURATION "$previous_config" >/dev/null
  azd env set CONTOSO_INSTRUCTION_SHA "$previous_sha" >/dev/null
  azd env set CONTOSO_TOOLSET "$previous_toolset" >/dev/null
  (( status == 0 )) || fail "$status" 'Deploying contoso-travel failed; the azd environment keeps its previous model, configuration, and toolset.'
  [[ -n "$new_version" ]] || fail 1 'azd deploy did not record AGENT_CONTOSO_TRAVEL_VERSION.'
}

smoke_test() {
  (cd src/agent && azd ai agent invoke --version "$1" --protocol responses \
    --new-session --new-conversation --no-prompt "$smoke_prompt")
}