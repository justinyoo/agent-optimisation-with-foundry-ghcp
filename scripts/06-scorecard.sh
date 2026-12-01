#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Turn v1's traces into a scorecard that defines a good answer.

Usage: bash scripts/06-scorecard.sh [--check] [--environment contoso-travel-NNNNNN]

Uploads the exploring and testing question sets, then asks Foundry to draft the
contoso-travel-scorecard from four inputs: v1's exploring traces (step 04), the
v1 agent itself, the exploring questions, and our guidance plus the Insights
findings (step 05). An existing scorecard is reused, never replaced, so every
version is graded the same way. --check runs the local checks only. The work is
done by src/scripts/build-scorecard.cs.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

apply=true
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --check) apply=false; shift ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

use_environment "$environment_arg"
arguments=(--project-endpoint "$project_endpoint")
if [[ "$apply" == true ]]; then
  [[ -f "$state_root/questions/exploring-v1-latest.json" ]] || fail 9 'Run scripts/04-run-questions.sh first; the scorecard is built from those traces.'
  [[ -f "$state_root/insights/findings.json" ]] || printf 'No saved Insights findings; drafting from traces and guidance only.\n'
  arguments=(--apply "${arguments[@]}")
fi
contoso_app build-scorecard "${arguments[@]}" >/dev/null
if [[ "$apply" == true ]]; then
  printf 'Open the draft under %s/scorecard/ and read it before scoring anything.\n' "$state_root"
else
  printf 'Build the scorecard with: bash scripts/06-scorecard.sh\n'
fi
