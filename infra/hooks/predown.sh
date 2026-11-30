#!/usr/bin/env bash
# azd predown hook (azure.yaml). Runs before every azd down, without prompts, and deletes the model deployments of
# every Cognitive Services (Foundry) account in the resource group. Azure does not delete an account that still has
# model deployments (CannotDeleteAccountWithDeployments), not even with its resource group; azd's own Foundry provider
# deletes them first for the same reason. azd down then deletes the resource group, and --purge purges what Azure
# soft-deleted. An account and its default project can only go together (CannotDeleteDefaultProject), which Azure
# currently refuses; scripts/12-teardown then reports what is left (see infra/README.md, Teardown). Running the hook
# again is safe: a missing account or group leaves nothing to delete. The hook never calls scripts/ and works from any
# directory.
set -euo pipefail

environment_name="${AZURE_ENV_NAME:-}"
if [[ ! "$environment_name" =~ ^contoso-travel-[0-9]{6}$ ]]; then
  printf 'Refusing to tear down azd environment "%s": session environments are named contoso-travel-NNNNNN.\n' "$environment_name" >&2
  exit 3
fi
resource_group="${AZURE_RESOURCE_GROUP:-rg-$environment_name}"
if [[ "$resource_group" != "rg-$environment_name" ]]; then
  printf 'Refusing to delete model deployments in %s: %s uses rg-%s.\n' "$resource_group" "$environment_name" "$environment_name" >&2
  exit 3
fi
subscription_id="${AZURE_SUBSCRIPTION_ID:-}"
if [[ -z "$subscription_id" ]]; then
  printf 'AZURE_SUBSCRIPTION_ID must be set in %s.\n' "$environment_name" >&2
  exit 2
fi

# True when az failed because the account or its resource group does not exist.
is_missing() {
  [[ "$1" == *'(ResourceNotFound)'* || "$1" == *'(ResourceGroupNotFound)'* ]]
}

# Stops the hook with az's message and exit code.
az_failed() {
  printf '%s\n' "$2" >&2
  printf '%s Fix the error above, then run azd down again.\n' "$3" >&2
  exit "$1"
}

status=0
accounts="$(az cognitiveservices account list --resource-group "$resource_group" --subscription "$subscription_id" \
  --query '[].name' -o tsv --only-show-errors 2>&1)" || status=$?
if (( status != 0 )); then
  is_missing "$accounts" || az_failed "$status" "$accounts" "Could not list the Foundry accounts in $resource_group."
  accounts=""
fi
accounts="${accounts//$'\r'/}"
if [[ -z "$accounts" ]]; then
  printf 'No Foundry account in %s; nothing to delete first.\n' "$resource_group"
  exit 0
fi

for account in $accounts; do
  status=0
  deployments="$(az cognitiveservices account deployment list --name "$account" --resource-group "$resource_group" \
    --subscription "$subscription_id" --query '[].name' -o tsv --only-show-errors 2>&1)" || status=$?
  if (( status != 0 )); then
    is_missing "$deployments" || az_failed "$status" "$deployments" "Could not list the model deployments of $account."
    printf 'Foundry account %s is already deleted.\n' "$account"
    continue
  fi
  for deployment in ${deployments//$'\r'/}; do
    printf 'Deleting model deployment %s of %s...\n' "$deployment" "$account"
    output="$(az cognitiveservices account deployment delete --name "$account" --resource-group "$resource_group" \
      --deployment-name "$deployment" --subscription "$subscription_id" --only-show-errors 2>&1)" \
      || az_failed "$?" "$output" "Could not delete model deployment $deployment of $account."
  done
  printf 'Foundry account %s has no model deployments; azd down deletes it with %s.\n' "$account" "$resource_group"
done
