#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Run read-only checks against the selected Contoso Travel session environment.

Usage: bash scripts/03-check.sh [--verbose] [--environment contoso-travel-NNNNNN]

Checks the environment and resource-group names, the five model deployments, the
Hosted Agent's live version, the portal's health and latest revision, the portal
identity's roles and the registry it pulls from, and the roles Agent Insights
needs. It also shows the Application Insights trace counts of the last 24 hours,
which never fail the check. It creates, updates, and deletes nothing. By default
it prints the failed checks, warnings, and READY or NOT READY; --verbose also
shows the passing checks, their details, and the trace counts. --environment
selects that azd environment first. The checks live in
src/scripts/check-deployment.cs, which the azd postup hook also runs (without the
trace counts).
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

verbose=false
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --verbose) verbose=true; shift ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

if [[ -n "$environment_arg" ]]; then
  is_session_environment "$environment_arg" || fail 2 'Environment must match contoso-travel-NNNNNN.'
  # azd reports a missing environment on stdout, so say it here.
  azd env select "$environment_arg" --no-prompt >/dev/null 2>&1 \
    || fail 2 "azd environment $environment_arg does not exist here. Create it with: bash scripts/02-setup.sh"
fi
arguments=()
[[ "$verbose" != true ]] || arguments+=(--verbose)
contoso_app check-deployment ${arguments[@]+"${arguments[@]}"} >/dev/null