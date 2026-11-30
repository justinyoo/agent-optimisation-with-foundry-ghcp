#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Score versions on the testing questions with the same scorecard, then compare.

Usage:
  bash scripts/07-score.sh run --label v1|v2|v2-quality|v2-alt|v3|v3-router|v3-student|v3-tools|v3-tools-student [--repeats N] [--environment brk330-NNNNNN]
  bash scripts/07-score.sh compare [--environment brk330-NNNNNN]

run      Scores one version on the 24 testing questions (default 3 repeats, so
         one noisy answer does not decide the result). Records each run in
         .azure/<environment>/scores/runs.jsonl. Billable.
compare  Prints one table: mean score, change vs v1, pass rate, easy/medium/hard,
         weakest area, speed, and tokens. A second table shows each scorecard
         dimension's average per version. Read-only.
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
    --label) label="$2"; shift 2 ;;
    --repeats) repeats="$2"; shift 2 ;;
    --environment) environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
case "$phase" in run|compare) ;; ""|--help|-h) usage; exit 0 ;; *) fail 2 "Unknown phase $phase." ;; esac

use_environment "$environment_arg"

if [[ "$phase" == "compare" ]]; then
  .venv/bin/python src/scripts/compare_scores.py
  exit 0
fi

[[ -n "$label" ]] || fail 2 'Pass --label v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, or v3-tools-student.'
key="$(label_key "$label")"
version="$(version_for "$label")"
[[ -n "$version" ]] || fail 9 "$label has not been built yet in $environment_name."
model="$(azd env get-value "BRK330_MODEL_$key")"
config="$(azd env get-value "BRK330_CONFIG_$key")"
[[ -f "src/agent/.agent_configs/$config/metadata.yaml" ]] || fail 10 "Config folder .agent_configs/$config is missing."

scores_dir="$state_root/scores"
mkdir -p "$scores_dir"

stamp="$(date -u '+%Y%m%dT%H%M%SZ')"
previous_rounds=0
if [[ -s "$scores_dir/runs.jsonl" ]]; then
  previous_rounds="$(jq -s --arg lbl "$label" '[.[] | select(.label == $lbl)] | length' "$scores_dir/runs.jsonl")"
fi
for (( round = 1; round <= repeats; round++ )); do
  number=$((previous_rounds + round))
  name="brk330-$label-$stamp-r$number"
  log="$scores_dir/$name.log"
  printf 'Scoring %s (version %s), round %d (%d of %d in this run)...\n' "$label" "$version" "$number" "$round" "$repeats"
  # The Foundry Evals API pins the agent version; azd ai eval run start cannot.
  .venv/bin/python src/scripts/score_version.py --version "$version" --name "$name" 2> >(tee "$log" >&2) > "$log.json" \
    || fail 11 "Scoring failed; read $log."
  eval_id="$(jq -r '.eval_id // empty' "$log.json")"
  run_id="$(jq -r '.run_id // empty' "$log.json")"
  [[ -n "$eval_id" && -n "$run_id" ]] || fail 11 "Could not find the eval and run IDs in $log.json."
  jq -nc --arg lbl "$label" --arg ver "$version" --arg eval_id "$eval_id" --arg run_id "$run_id" --arg name "$name" \
    '{"label": $lbl, "version": $ver, "eval_id": $eval_id, "run_id": $run_id, "name": $name}' >> "$scores_dir/runs.jsonl"
done
printf 'Done. Compare versions with: bash scripts/07-score.sh compare\n'
