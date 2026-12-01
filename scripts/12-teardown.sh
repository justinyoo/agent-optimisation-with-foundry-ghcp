#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Delete and purge a generated Contoso Travel session environment.

Usage: bash scripts/12-teardown.sh [--environment contoso-travel-NNNNNN] [--yes]

Runs azd down --force --purge for the selected azd environment, or the one
--environment names. azd first runs the predown hook (infra/hooks/predown.sh),
which deletes the Foundry model deployments: Azure does not delete an account
that still has any. The script refuses environments outside
contoso-travel-NNNNNN and resource groups other than rg-<environment> in the
rg-contoso-travel-NNNNNN namespace. Unless you pass --yes, it asks twice: the
full resource-group name, then an explicit y/N purge approval.

Azure can take up to an hour to delete the resource group. If the group is
still there afterwards, the script lists what is left, keeps the local azd
environment, and exits 6; run it again later. Azure currently refuses to
delete a Foundry account with its default project (CannotDeleteDefaultProject),
which leaves the account and its project behind (see infra/README.md).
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
  # azd reports a missing environment on stdout, so say it here.
  azd env select "$environment_arg" --no-prompt >/dev/null 2>&1 \
    || fail 3 "azd environment $environment_arg does not exist here; nothing deleted."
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

printf 'Azure can take up to an hour to delete %s.\n' "$resource_group"
status=0
azd down --force --purge --no-prompt || status=$?
if [[ "$(az group exists --name "$resource_group" --subscription "$subscription_id")" != "true" ]]; then
  (( status == 0 )) \
    || fail "$status" "azd down failed (exit code $status) after deleting $resource_group. Fix the error above, then run this script again."
  printf 'Deleted and purged %s.\n' "$resource_group"
  exit 0
fi

# The group survived: list what is left and explain the known platform issue.
remaining="$(az resource list --resource-group "$resource_group" --subscription "$subscription_id" \
  --query '[].type' -o tsv)" || remaining=""
remaining="${remaining//$'\r'/}"
printf '%s is not fully torn down (azd down exit code %d). Remaining resources:\n' "$resource_group" "$status" >&2
foundry_only=false
if [[ -n "$remaining" ]]; then
  foundry_only=true
fi
while IFS= read -r type; do
  [[ -n "$type" ]] || continue
  printf '  %s\n' "$type" >&2
  case "$(printf '%s' "$type" | tr '[:upper:]' '[:lower:]')" in
    microsoft.cognitiveservices/accounts | microsoft.cognitiveservices/accounts/projects) ;;
    *) foundry_only=false ;;
  esac
done <<<"$remaining"
[[ -n "$remaining" ]] || printf '  (none listed; Azure may still be deleting the group)\n' >&2
if [[ "$foundry_only" == true ]]; then
  printf 'Azure is refusing to delete the Foundry account with its default project (CannotDeleteDefaultProject). This is an Azure platform issue outside this repository.\n' >&2
  printf 'The remaining account has no model deployments and incurs no charge.\n' >&2
  printf 'Run this script again later, or delete %s in the Azure portal once Azure resolves it.\n' "$resource_group" >&2
  printf 'The local azd environment %s is kept so that the rerun works.\n' "$environment_name" >&2
else
  printf 'Fix the problem above, then run this script again. The local azd environment %s is kept.\n' "$environment_name" >&2
fi
exit 6
