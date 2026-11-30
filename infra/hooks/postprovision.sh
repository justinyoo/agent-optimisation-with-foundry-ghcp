#!/usr/bin/env bash
# azd postprovision hook (azure.yaml). Waits up to 10 minutes until the Foundry project's data plane accepts the
# signed-in account (src/scripts/foundry-ready.cs). A new project and new role assignments take minutes to settle, and
# the agent deploy that follows fails until they do. Read-only and without prompts; the hook never calls scripts/.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
export DOTNET_NOLOGO=1

status=0
dotnet run --file "$repo_root/src/scripts/foundry-ready.cs" -- --timeout 600 >/dev/null || status=$?
if (( status != 0 )); then
  printf 'The Foundry project is not ready for the agent deploy (exit code %d). Fix the problem above, or wait for new role assignments to propagate, then run: azd provision\n' "$status" >&2
  exit "$status"
fi
