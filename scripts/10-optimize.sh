#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Let Agent Optimizer try better instructions for the version you picked.

Usage: bash scripts/10-optimize.sh PHASE [--from-label v1|v2|v2-quality|v2-alt] [--candidate ID] [--watch]
                                  [--environment brk330-NNNNNN]

Phases:
  submit  Start one optimizer job (3 candidates) from the chosen version.
          It practices on the 12 practice questions, never the testing ones.
  status  Show the job and each candidate's practice score. Add --watch to keep
          checking until the job finishes.
  apply   Download one candidate's files into src/agent/.agent_configs/<ID>/.

Nothing goes live here. Read every candidate, then use scripts/11-promote.sh to
turn the one you trust into v3 and retest it on the testing questions.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

phase="${1:-}"
if [[ -n "$phase" ]]; then shift; fi
from_label="v1"
candidate=""
watch=false
environment_arg=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --from-label) from_label="$2"; shift 2 ;;
    --candidate) candidate="$2"; shift 2 ;;
    --watch) watch=true; shift ;;
    --environment) environment_arg="$2"; shift 2 ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done
if [[ "$phase" == "--help" || "$phase" == "-h" || -z "$phase" ]]; then usage; exit 0; fi
case "$phase" in submit|status|apply) ;; *) fail 2 "Unknown phase: $phase" ;; esac

use_environment "$environment_arg"
state_dir="$state_root/optimizer"
mkdir -p "$state_dir"
operation_id_file="$state_dir/operation-id.txt"

case "$phase" in
  submit)
    if [[ -s "$operation_id_file" ]]; then
      printf 'Reusing optimizer job %s. Check it with: bash scripts/10-optimize.sh status\n' "$(cat "$operation_id_file")"
      exit 0
    fi
    key="$(label_key "$from_label")"
    version="$(version_for "$from_label")"
    [[ -n "$version" ]] || fail 9 "$from_label has not been built yet in $environment_name."
    model="$(azd env get-value "BRK330_MODEL_$key")"
    agent_config="$(azd env get-value "BRK330_CONFIG_$key")"
    # Use the request schema, not the removed agent eval.yaml schema.
    .venv/bin/python - "$version" "$model" "$agent_config" <<'PY'
import json
import sys
from pathlib import Path

import yaml

version, model, agent_config = sys.argv[1:]
settings = yaml.safe_load(Path("src/agent/eval.yaml").read_text(encoding="utf-8"))
options = settings["options"]
config_dir = Path("src/agent/.agent_configs") / agent_config
metadata = yaml.safe_load((config_dir / "metadata.yaml").read_text(encoding="utf-8"))
instructions = (config_dir / metadata["instruction_file"]).read_text(encoding="utf-8")
rows = [json.loads(line) for line in Path("data/questions/exploring.jsonl").read_text(encoding="utf-8").splitlines() if line.strip()]
practice = [row for row in rows if row.get("practice")]
if len(practice) != 12:
    raise ValueError(f"expected 12 practice rows, found {len(practice)}")
if not instructions.strip():
    raise ValueError("baseline instructions must not be empty")
practice_dir = Path("src/agent/.eval-practice")
practice_dir.mkdir(exist_ok=True)
(practice_dir / "practice.jsonl").write_text("".join(json.dumps(row) + "\n" for row in practice), encoding="utf-8")
request = {
    "display_name": "brk330-practice",
    "target_configuration": {"type": "foundry_agent", "name": settings["agent"]["name"], "version": version},
    "optimization_model_configuration": {"model": options["optimization_model"]},
    "optimization_configuration": {
        "type": "agent_optimization",
        "agent_optimization_space": {"target_attributes": ["instructions"]},
        "baseline_agent_configuration": {"system_prompt": instructions, "current_model": model},
        "candidate_search_configuration": {"max_candidates": options["max_candidates"]},
        "evaluation_configuration": {
            "training_set": {"type": "target_completion", "source": {"type": "inline", "test_cases": practice}},
            "evaluators": settings["evaluators"],
            "evaluation_model": {"model": options["eval_model"]},
        },
    },
}
(practice_dir / "request.yaml").write_text(yaml.safe_dump(request, sort_keys=False), encoding="utf-8")
PY
    log="$state_dir/submit.log"
    recorded_version="$(azd env get-value AGENT_CONTOSO_TRAVEL_VERSION)"
    source_metadata="src/agent/.agent_configs/$agent_config/metadata.yaml"
    cp "$source_metadata" "$state_dir/source-metadata.yaml"
    restore_local_state() {
      cp "$state_dir/source-metadata.yaml" "$source_metadata"
      azd env set AGENT_CONTOSO_TRAVEL_VERSION "$recorded_version" >/dev/null
    }
    trap restore_local_state EXIT
    azd env set AGENT_CONTOSO_TRAVEL_VERSION "$version" >/dev/null
    printf 'Starting the optimizer from %s (contoso-travel version %s, model %s)...\n' "$from_label" "$version" "$model"
    (cd src/agent && azd ai agent optimize --agent contoso-travel \
      --config .eval-practice/request.yaml \
      --no-wait --no-prompt) 2>&1 | tee "$log"
    operation_id="$(grep -Eo 'opt_[A-Za-z0-9_-]+' "$log" | tail -1 || true)"
    [[ -n "$operation_id" ]] || fail 8 "No optimizer job ID returned; read $log."
    printf '%s\n' "$operation_id" > "$operation_id_file"
    printf '%s\n' "$from_label" > "$state_dir/from-label.txt"
    printf 'Optimizer job started: %s\nCheck it with: bash scripts/10-optimize.sh status\n' "$operation_id"
    ;;

  status)
    [[ -s "$operation_id_file" ]] || fail 9 'Run submit first.'
    operation_id="$(cat "$operation_id_file")"
    # Passing --project-endpoint returns an empty result; azd resolves the project itself.
    watch_flag=()
    [[ "$watch" != true ]] || watch_flag=(--watch)
    (cd src/agent && azd ai agent optimize status "$operation_id" ${watch_flag[@]+"${watch_flag[@]}"} --no-prompt)
    (cd src/agent && azd ai agent optimize status "$operation_id" --output json --no-prompt) > "$state_dir/status.json"
    printf '\nFull details saved to %s/status.json\n' "$state_dir"
    printf 'Read every candidate before choosing one. A higher practice score is a hint, not proof.\n'
    printf 'Download one with: bash scripts/10-optimize.sh apply --candidate <ID>\n'
    ;;

  apply)
    [[ -n "$candidate" ]] || fail 2 'Pass --candidate <ID> from the status output.'
    cp azure.yaml "$state_dir/azure.yaml.before-apply"
    # optimize apply also rewrites the baseline config; keep every existing version's files as they were.
    rm -rf "$state_dir/agent_configs.before-apply"
    cp -R src/agent/.agent_configs "$state_dir/agent_configs.before-apply"
    (cd src/agent && azd ai agent optimize apply --agent contoso-travel --candidate "$candidate" --no-prompt)
    if ! cmp -s azure.yaml "$state_dir/azure.yaml.before-apply"; then
      cp "$state_dir/azure.yaml.before-apply" azure.yaml
      printf 'Kept azure.yaml unchanged; versions pick their config through CONTOSO_CONFIGURATION.\n'
    fi
    for saved in "$state_dir/agent_configs.before-apply"/*/; do
      name="$(basename "$saved")"
      [[ "$name" != "$candidate" ]] || continue
      if ! diff -rq "$saved" "src/agent/.agent_configs/$name" >/dev/null 2>&1; then
        rm -rf "src/agent/.agent_configs/$name"
        cp -R "$saved" "src/agent/.agent_configs/$name"
        printf 'Kept .agent_configs/%s unchanged; the candidate lives in its own folder.\n' "$name"
      fi
    done
    [[ -s "src/agent/.agent_configs/$candidate/metadata.yaml" ]] || fail 10 "Candidate files did not arrive in src/agent/.agent_configs/$candidate/."
    printf 'Candidate files: src/agent/.agent_configs/%s/\n' "$candidate"
    printf 'Compare its instructions.md with the baseline, then run:\n'
    printf '  bash scripts/11-promote.sh deploy --candidate %s\n' "$candidate"
    ;;
esac