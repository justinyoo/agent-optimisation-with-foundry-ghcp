#!/usr/bin/env bash
# azd postup hook (azure.yaml). Checks the deployment azd up just finished with src/scripts/check-deployment.cs, the
# same checks as scripts/03-check except traces: nothing has called the agent yet. The new agent version, the new
# portal revision, and the portal's health can need a few minutes to settle, so while those are the only failures
# (the app reports them as retryable) the hook checks again every 15 seconds for up to 3 minutes. Read-only and
# without prompts; the hook never calls scripts/.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_NOLOGO=1
wait_seconds=180
interval_seconds=15

started="$(date +%s)"
attempt=1
while true; do
  status=0
  retryable="$(dotnet run --file "$repo_root/src/scripts/check-deployment.cs" -- --skip traces --query retryable)" || status=$?
  if (( status == 0 )); then
    exit 0
  fi
  elapsed=$(( $(date +%s) - started ))
  if [[ "$retryable" != true ]] || (( elapsed + interval_seconds > wait_seconds )); then
    break
  fi
  printf 'The deployment is still settling (check %d, %d s so far); checking again in %d s.\n' "$attempt" "$elapsed" "$interval_seconds"
  sleep "$interval_seconds"
  attempt=$((attempt + 1))
done

if [[ "$retryable" == true ]]; then
  printf 'The deployment did not settle within %d seconds.\n' "$wait_seconds" >&2
fi
printf 'The deployment check failed (exit code %d). Fix the failures above, then check again: bash scripts/03-check.sh\n' "$status" >&2
exit "$status"
