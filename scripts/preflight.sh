#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Run read-only Contoso Travel Azure and toolchain readiness checks.

Usage: bash scripts/preflight.sh [--subscription NAME_OR_ID] [--location REGION] [--output FILE] [--verbose]

Set CONTOSO_SUBSCRIPTION and CONTOSO_LOCATION, or pass --subscription and
--location; flags override the variables.

The command creates no Azure resources and does not change the Azure CLI's
default subscription. It checks the toolchain, both sign-ins, the subscription,
and the region's model catalog and quota for the five model deployments, and
records optional advanced capability findings separately. A subscription that
runs on credits must build the images locally (remoteBuild: false in
azure.yaml), because ACR Tasks don't run on free credits. It exits 5 when a core
model is unavailable or the images can't build remotely. By default it prints
only READY or NOT READY; --verbose prints the redacted report, and --output FILE
saves the full report, including subscription and principal IDs. The checks live
in src/scripts/preflight.cs, which the azd preprovision hook also runs.
EOF
}

caller_dir="$PWD"
source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

subscription="${CONTOSO_SUBSCRIPTION:-}"
location="${CONTOSO_LOCATION:-}"
output=""
verbose=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --subscription) require_value "$@"; subscription="$2"; shift 2 ;;
    --location) require_value "$@"; location="$2"; shift 2 ;;
    --output) require_value "$@"; output="$2"; shift 2 ;;
    --verbose) verbose=true; shift ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

if [[ -z "$subscription" || -z "$location" ]]; then
  fail 2 'Set CONTOSO_SUBSCRIPTION and CONTOSO_LOCATION, or pass --subscription and --location.'
fi
arguments=(--subscription "$subscription" --location "$location")
if [[ -n "$output" ]]; then
  # _common.sh moved to the repository root; keep a relative path relative to where the command ran.
  [[ "$output" == /* ]] || output="$caller_dir/$output"
  arguments+=(--output "$output")
fi
[[ "$verbose" != true ]] || arguments+=(--verbose)
contoso_app preflight "${arguments[@]}" >/dev/null