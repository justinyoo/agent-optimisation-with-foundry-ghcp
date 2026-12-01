#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Score versions on the testing questions with the same scorecard, then compare.

Usage:
  bash scripts/07-score.sh run --label v1|v2|v2-quality|v2-alt|v3|v3-router|v3-student|v3-tools|v3-tools-student|v4 [--repeats N] [--environment contoso-travel-NNNNNN]
  bash scripts/07-score.sh compare [--environment contoso-travel-NNNNNN]

run      Scores one version on the 24 testing questions (default 3 repeats, so
         one noisy answer does not decide the result). Records each run in
         .azure/<environment>/scores/runs.jsonl. Billable.
compare  Prints three tables: each version (mean score, change vs v1, pass rate,
         easy/medium/hard, weakest area, speed, tokens), the climb (each version
         against the best version so far, with a 95% interval, the policy
         dimensions, the cost per answer, and whether it is the new best), and
         each scorecard dimension's average per version. Saves summary.md and
         the climb.svg chart under .azure/<environment>/scores/. Read-only.

Scoring runs in src/scripts/score-version.cs and the comparison in
src/scripts/compare-scores.cs.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

phase="${1:-}"
[[ -z "$phase" ]] || shift
label=""
repeats=3
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --label) require_value "$@"; label="$2"; shift 2 ;;
    --repeats) require_value "$@"; repeats="$2"; shift 2 ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
case "$phase" in run|compare) ;; ""|--help|-h) usage; exit 0 ;; *) fail 2 "Unknown phase $phase." ;; esac
if [[ "$phase" == run ]]; then
  [[ -n "$label" ]] || fail 2 'Pass --label v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, v3-tools-student, or v4.'
  [[ "$repeats" =~ ^[1-9][0-9]*$ ]] || fail 2 'Repeats must be a whole number of at least 1.'
  label_key "$label" >/dev/null
fi

use_environment "$environment_arg"

if [[ "$phase" == compare ]]; then
  contoso_app compare-scores >/dev/null
  exit 0
fi

label_info="$(contoso_app config-info label "$label" --query version,config)"
{
  read -r version || true
  read -r config || true
} <<<"$label_info"
[[ -n "$version" ]] || fail 9 "$label has not been built yet in $environment_name."
[[ -f "src/agent/.agent_configs/$config/metadata.yaml" ]] || fail 10 "Config folder .agent_configs/$config is missing."

# The Foundry Evals API pins the agent version; azd ai eval run start cannot. The app names the rounds, keeps a log of
# each one in the scores folder, and records them in runs.jsonl.
contoso_app score-version --label "$label" --version "$version" --repeats "$repeats" >/dev/null \
  || fail 11 "Scoring failed; read the round log in $state_root/scores/."
printf 'Done. Compare versions with: bash scripts/07-score.sh compare\n'
