#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Ask Agent Insights to read recent traces and explain where the agent struggles.

Usage: bash scripts/05-insights.sh [--label v1] [--inspect] [--lookback-hours N] [--environment contoso-travel-NNNNNN]

By default this starts one Insights run over the last 3 hours of traces using
the insights-judge deployment, waits for it, prints the findings, and saves
them (without IDs) to .azure/<environment>/insights/findings.json so step 06
can use them. --inspect only reads and saves existing findings.

--label names whose traces you're checking. v1 saves to findings.json (used by
step 06); any other label saves to findings-<label>.json, so a later check on
v3 never overwrites v1's findings. Insights reads every trace in the window, so
for a later check, run the exploring questions on that version first and use a
short window (for example --lookback-hours 1). The run is driven by
src/scripts/run-agent-insights.cs.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

run_insights=true
lookback=3
label="v1"
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --inspect) run_insights=false; shift ;;
    --lookback-hours) require_value "$@"; lookback="$2"; shift 2 ;;
    --label) require_value "$@"; label="$2"; shift 2 ;;
    --environment) require_value "$@"; environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
label_key "$label" >/dev/null

use_environment "$environment_arg"
version="$(version_for "$label")"
[[ -f "$state_root/questions/exploring-v$version-latest.json" ]] || \
  printf 'Tip: run bash scripts/04-run-questions.sh --label %s first so there are fresh traces to read.\n' "$label"
save_file="$state_root/insights/findings.json"
[[ "$label" == v1 ]] || save_file="$state_root/insights/findings-$label.json"

arguments=(--lookback-hours "$lookback" --model-deployment insights-judge --project-endpoint "$project_endpoint" --save "$save_file")
[[ "$run_insights" != true ]] || arguments=(--run "${arguments[@]}")
contoso_app run-agent-insights "${arguments[@]}" >/dev/null
