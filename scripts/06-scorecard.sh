#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Register the locked scorecard and let Rubric Evaluator draft one from v1's traces.

Usage: bash scripts/06-scorecard.sh [--check] [--environment contoso-travel-NNNNNN]

Uploads the exploring and testing question sets and registers data/scorecard.json
as contoso-travel-scorecard: the reviewed, locked scorecard that step 07 scores
every version with, the same in every environment. Then asks Foundry to draft
contoso-travel-scorecard-draft from four inputs: v1's exploring traces (step 04),
the v1 agent itself, the exploring questions, and our guidance plus the Insights
findings (step 05), and shows how the draft compares with the locked scorecard.
Without a v1 exploring run it skips the draft. Existing evaluators are reused,
never replaced. --check runs the local checks only. The work is done by
src/scripts/build-scorecard.cs.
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
  if [[ ! -f "$state_root/questions/exploring-v1-latest.json" ]]; then
    printf 'No v1 exploring run yet: registering the locked scorecard only. Run scripts/04-run-questions.sh, then this step again, to see the draft.\n'
  elif [[ ! -f "$state_root/insights/findings.json" ]]; then
    printf 'No saved Insights findings; drafting from traces and guidance only.\n'
  fi
  arguments=(--apply "${arguments[@]}")
fi
contoso_app build-scorecard "${arguments[@]}" >/dev/null
if [[ "$apply" != true ]]; then
  printf 'Build the scorecard with: bash scripts/06-scorecard.sh\n'
elif [[ -f "$state_root/questions/exploring-v1-latest.json" ]]; then
  printf 'Both scorecards are saved under %s/scorecard/. Read the draft next to data/scorecard.json before scoring.\n' "$state_root"
else
  printf 'The locked scorecard is saved under %s/scorecard/. Score v1 with: bash scripts/07-score.sh run --label v1\n' "$state_root"
fi
