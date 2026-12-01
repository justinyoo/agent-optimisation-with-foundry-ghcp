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

Azure can take up to an hour to delete the resource group. Output from azd is
shown after it finishes. If only Foundry accounts/projects remain, the script
checks each account for model deployments and reports a limited success only
when azd succeeded or reported the recognized default-project deletion timeout.
Other errors, remaining deployments, and failed checks remain failures.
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
printf 'azd output will be displayed when it finishes.\n'
down_output="$(azd down --force --purge --no-prompt 2>&1)" || status=$?
printf '%s\n' "$down_output"
exists="$(az group exists --name "$resource_group" --subscription "$subscription_id")" \
  || fail 6 "Could not check whether $resource_group exists (azd down exit code $status)."
exists="${exists//$'\r'/}"
[[ "$exists" == true || "$exists" == false ]] \
  || fail 6 "Invalid resource group existence response for $resource_group (azd down exit code $status)."
if [[ "$exists" == false ]]; then
  (( status == 0 )) \
    || fail "$status" "azd down failed (exit code $status) after deleting $resource_group. Fix the error above, then run this script again."
  printf 'Deleted and purged %s.\n' "$resource_group"
  exit 0
fi

# Only recognize the observed azd resource-group timeout, not an arbitrary azd failure.
known_timeout=false
if (( status != 0 )) && grep -qx 'ERROR CODE: ResourceGroupDeletionTimeout' <<<"$down_output" \
  && grep -Fq '"message": "{\"error\":{\"code\":\"CannotDeleteDefaultProject\",\"message\":\"Could not delete project because it is the default project for the account. The default project can only be deleted as part of deleting the account.\"}}"' <<<"$down_output" \
  && [[ "$(grep -c '^ERROR:' <<<"$down_output")" == 1 ]] \
  && [[ "$(grep -c '(x) Failed:' <<<"$down_output")" == 1 ]] \
  && ! grep -Ev '^[[:space:]]*$|^Deleting all resources and deployed code on Azure \(azd down\)$|^Local application code is not deleted when running .azd down.\.$|^Discovering resources to delete\.\.\.$|^Deleting your resources can take some time\.$|^Purging Log Analytics Workspace: |^[[:space:]]*\(✓\) Done: Purging Log Analytics Workspace: |^Deleting resource group |^[[:space:]]*\(x\) Failed: Failed deleting resource group |^ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: |^[-]+$|^RESPONSE 409: 409 Conflict$|^ERROR CODE: ResourceGroupDeletionTimeout$|^[[:space:]]*([{}]|\[|\]|,)+[[:space:]]*$|^[[:space:]]*"error": \{$|^[[:space:]]*"code": "ResourceGroupDeletionTimeout",?$|^[[:space:]]*"message": "Deletion of resource group .*|^[[:space:]]*"details": \[$|^[[:space:]]*"target": ".*/providers/Microsoft.CognitiveServices/accounts/.*",?$|^[[:space:]]*"message": .*CannotDeleteDefaultProject|^TraceID: |^Deleting model deployment |^Foundry account .* has no model deployments; azd down deletes it with |^Foundry account .* is already deleted\.$|^No Foundry account .*nothing to delete first\.$' <<<"$down_output" >/dev/null \
  && ! grep -Ei 'error|failed|failure|"code"' <<<"$down_output" | grep -Eiv \
    '^[[:space:]]*\(x\) Failed: Failed deleting resource group |^ERROR: deleting infrastructure: error deleting Azure resources: deleting resource groups: deleting resource group: |^ERROR CODE: ResourceGroupDeletionTimeout[[:space:]]*$|^[[:space:]]*"error": \{|^[[:space:]]*"code": "ResourceGroupDeletionTimeout",?[[:space:]]*$|^[[:space:]]*"message": .*CannotDeleteDefaultProject' >/dev/null; then
  known_timeout=true
fi

remaining="$(az resource list --resource-group "$resource_group" --subscription "$subscription_id" \
  --query '[].[type,id]' -o tsv)" \
  || fail 6 "Could not list resources in $resource_group (azd down exit code $status)."
remaining="${remaining//$'\r'/}"
printf '%s still exists (azd down exit code %d). Remaining resources:\n' "$resource_group" "$status" >&2
foundry_only=true
accounts=()
projects=()
account_count=0
prefix="$(printf '/subscriptions/%s/resourceGroups/%s/providers/Microsoft.CognitiveServices/accounts/' \
  "$subscription_id" "$resource_group" | tr '[:upper:]' '[:lower:]')"
while IFS=$'\t' read -r type id extra; do
  [[ -n "$type" ]] || continue
  printf '  %s %s\n' "$type" "$id" >&2
  [[ -n "$id" && -z "${extra:-}" ]] || foundry_only=false
  lower_id="$(printf '%s' "$id" | tr '[:upper:]' '[:lower:]')"
  case "$(printf '%s' "$type" | tr '[:upper:]' '[:lower:]')" in
    microsoft.cognitiveservices/accounts)
      [[ "$lower_id" == "$prefix"* && "${lower_id#"$prefix"}" != */* && -n "${lower_id#"$prefix"}" ]] || foundry_only=false
      accounts+=("$id")
      account_count=$((account_count + 1)) ;;
    microsoft.cognitiveservices/accounts/projects)
      [[ "$lower_id" == "$prefix"* && "${lower_id#"$prefix"}" =~ ^[^/]+/projects/[^/]+$ ]] || foundry_only=false
      projects+=("$lower_id") ;;
    *) foundry_only=false ;;
  esac
done <<<"$remaining"
[[ -n "$remaining" ]] || printf '  (none listed; Azure may still be deleting the group)\n' >&2
[[ "$account_count" -gt 0 ]] || foundry_only=false
# Bash 3.2 treats empty arrays as unset under nounset.
for project in ${projects[@]+"${projects[@]}"}; do
  matched=false
  for id in ${accounts[@]+"${accounts[@]}"}; do
    lower_id="$(printf '%s' "$id" | tr '[:upper:]' '[:lower:]')"
    [[ "$lower_id" != "${project%/projects/*}" ]] || matched=true
  done
  [[ "$matched" == true ]] || foundry_only=false
done
if [[ "$foundry_only" == true ]]; then
  for id in ${accounts[@]+"${accounts[@]}"}; do
    # az cognitiveservices account show has no --ids option; it needs the name and resource group.
    account="${id##*/}"
    kind="$(az cognitiveservices account show --name "$account" --resource-group "$resource_group" \
      --subscription "$subscription_id" --query kind -o tsv)" \
      || fail 6 "Could not verify account $id."
    [[ "${kind//$'\r'/}" == AIServices ]] || fail 6 "Account $id is not a Foundry AIServices account."
    deployments="$(az cognitiveservices account deployment list --name "$account" --resource-group "$resource_group" \
      --subscription "$subscription_id" --query '[].name' -o tsv)" \
      || fail 6 "Could not verify model deployments for $id."
    [[ -z "${deployments//$'\r'/}" ]] || fail 6 "Model deployments remain in $id: $deployments"
  done
  if (( status == 0 )) || [[ "$known_timeout" == true ]]; then
    printf 'Limited success: only the Foundry accounts/projects above remain in %s; no model deployments were listed.\n' "$resource_group" >&2
    printf 'The resource group and these resources still exist and may incur costs (including hosted-agent usage). Check Azure billing and retry cleanup later. azd exit code: %d.\n' "$status" >&2
    exit 0
  fi
fi
printf 'Teardown is incomplete or azd reported another failure. Investigate the output above; retry cleanup for %s.\n' "$resource_group" >&2
exit 6
