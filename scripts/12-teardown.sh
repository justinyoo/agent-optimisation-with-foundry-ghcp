#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Delete and purge a generated Contoso Travel session environment.

Usage: bash scripts/12-teardown.sh [--environment contoso-travel-NNNNNN] [--yes]

Runs azd down --force --purge for the selected azd environment, or the one
--environment names. The script refuses environments outside
contoso-travel-NNNNNN and resource groups other than rg-<environment> in the
rg-contoso-travel-NNNNNN namespace. Unless you pass --yes, it asks twice: the full
resource-group name, then an explicit y/N purge approval.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

environment_arg=""
assume_yes=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --yes|-y) assume_yes=true; shift ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

if [[ -n "$environment_arg" ]]; then
  is_session_environment "$environment_arg" \
    || fail 3 "Refusing environment $environment_arg: only contoso-travel-NNNNNN environments can be torn down."
  azd env select "$environment_arg" >/dev/null
fi
environment_name="$(env_value AZURE_ENV_NAME)"
is_session_environment "$environment_name" \
  || fail 3 "Refusing environment ${environment_name:-(none selected)}: only contoso-travel-NNNNNN environments can be torn down."
resource_group="$(env_value AZURE_RESOURCE_GROUP)"
# A first provision that failed early never recorded the group; main.bicep names it rg-<environment>.
[[ -n "$resource_group" ]] || resource_group="rg-$environment_name"
if ! is_session_resource_group "$resource_group" || [[ "$resource_group" != "rg-$environment_name" ]]; then
  fail 3 "Refusing to delete unsafe resource group: $resource_group"
fi
subscription_id="$(env_value AZURE_SUBSCRIPTION_ID)"
[[ -n "$subscription_id" ]] || fail 3 "AZURE_SUBSCRIPTION_ID is not set in $environment_name."
subscription_name="$(az account show --subscription "$subscription_id" --query name -o tsv)"
printf 'Subscription:   %s (%s)\nEnvironment:    %s\nResource group: %s\n' \
  "$subscription_name" "$subscription_id" "$environment_name" "$resource_group"

if [[ "$assume_yes" != true ]]; then
  [[ -t 0 ]] || fail 2 'Confirmation requires a terminal. Pass --yes to delete without asking.'
  read -r -p "Type the full resource group name to confirm deletion: " confirmation
  [[ "$confirmation" == "$resource_group" ]] || fail 4 'Confirmation did not match; nothing deleted.'
  read -r -p "Permanently delete and purge this resource group? [y/N]: " purge_confirmation
  [[ "$purge_confirmation" =~ ^[Yy]$ ]] || fail 5 'Purge was not approved; nothing deleted.'
fi

azd down --force --purge --no-prompt
if [[ "$(az group exists --name "$resource_group" --subscription "$subscription_id")" == "true" ]]; then
  fail 6 "Resource group deletion was submitted but $resource_group still exists. Verify in Azure."
fi
printf 'Deleted and purged %s.\n' "$resource_group"