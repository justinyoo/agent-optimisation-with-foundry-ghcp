#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Run all non-cloud BRK330 validation checks.

Usage: bash scripts/01-validate.sh [--verbose]

Requires the supported dev container and completed post-create setup. The command
reads repository files, compiles code/templates, and runs tests. It creates no
Azure resources and does not authenticate. Successful check output is hidden by
default; --verbose shows it.
EOF
}

verbose=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --verbose) verbose=true; shift ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

validation_log="$(mktemp)"
bicep_output_dir=""
cleanup() {
  rm -f "$validation_log"
  [[ -z "$bicep_output_dir" ]] || rm -rf "$bicep_output_dir"
}
report_failure() {
  status=$?
  trap - ERR
  printf 'Local validation: NOT READY.\n' >&2
  exit "$status"
}
run_check() {
  if [[ "$verbose" == true ]]; then
    "$@"
    return
  fi
  if "$@" >"$validation_log" 2>&1; then
    return
  else
    status=$?
  fi
  cat "$validation_log" >&2
  return "$status"
}
trap cleanup EXIT
trap report_failure ERR

# -----------------------------------------------------------------------------
# Resolve the repository Python environment before running any checks.
python_bin="${PYTHON_BIN:-.venv/bin/python}"
if [[ "$python_bin" == */* ]]; then
  python_available=false
  [[ -x "$python_bin" ]] && python_available=true
else
  python_available=false
  command -v "$python_bin" >/dev/null 2>&1 && python_available=true
fi
if [[ "$python_available" != true ]]; then
  printf 'Python environment not found at %s. Rebuild the container or run post-create.\n' "$python_bin" >&2
  printf 'Local validation: NOT READY.\n' >&2
  exit 2
fi

# -----------------------------------------------------------------------------
# Validate fixtures, the three question sets, and the scorecard inputs.
run_check "$python_bin" src/scripts/validate_fixtures.py
run_check "$python_bin" src/scripts/questions.py
run_check "$python_bin" src/scripts/build_scorecard.py

# -----------------------------------------------------------------------------
# Compile source, run focused agent/web tests, and parse browser JavaScript.
run_check "$python_bin" -m compileall -q src scripts/switch-agent-version.py
run_check "$python_bin" -m pytest -q src/agent/tests src/web/tests
run_check node --check src/web/static/app.js

# -----------------------------------------------------------------------------
# Parse standalone JSON configuration files.
for file in \
  .devcontainer/devcontainer.json \
  .vscode/mcp.json \
  data/scorecard-guidance.json \
  data/fine-tuning-review.json; do
  "$python_bin" -m json.tool "$file" >/dev/null
done

# -----------------------------------------------------------------------------
# Verify model deployments and the shared test config together.
"$python_bin" - <<'PY'
import json
import yaml
from pathlib import Path
manifest = yaml.safe_load(Path("azure.yaml").read_text(encoding="utf-8"))
assert manifest["name"] == "contoso-travel"
assert manifest["infra"] == {"provider": "bicep", "path": "infra"}, manifest["infra"]
assert "workflows" not in manifest
assert set(manifest["services"]) == {"ai-project", "contoso-travel", "web"}
assert manifest["services"]["ai-project"] == {"host": "azure.ai.project"}
agent_service = manifest["services"]["contoso-travel"]
assert agent_service["host"] == "azure.ai.agent"
assert agent_service["language"] == "docker"
assert agent_service["docker"] == {"path": "Dockerfile", "context": "../..", "remoteBuild": True}
web_service = manifest["services"]["web"]
assert web_service["project"] == "src/web/ContosoTravel.Web"
assert web_service["host"] == "containerapp"
assert web_service["language"] == "docker"
assert web_service["docker"] == {"path": "Dockerfile", "context": "../../..", "remoteBuild": True}
assert "env" not in web_service
hooks = [(Path("."), manifest["hooks"][name]) for name in ("preprovision", "postprovision", "postup")]
hooks.append((Path(agent_service["project"]), agent_service["hooks"]["postdeploy"]))
for folder, hook in hooks:
  for platform, shell, extension in (("posix", "sh", ".sh"), ("windows", "pwsh", ".ps1")):
    assert hook[platform]["shell"] == shell and hook[platform]["run"].endswith(extension), hook
    assert (folder / hook[platform]["run"]).resolve().is_file(), hook[platform]["run"]
parameters = json.loads(Path("infra/main.parameters.json").read_text(encoding="utf-8"))["parameters"]
capacity = {
  deployment["name"]: deployment["sku"]["capacity"]
  for deployment in parameters["deployments"]["value"]
}
assert capacity == {
  "gpt-5.4": 300,
  "gpt-5.4-mini": 300,
  "gpt-4.1-mini": 100,
  "model-router": 300,
  "insights-judge": 500,
}, capacity
candidate_selector = manifest["services"]["contoso-travel"]["env"]["OPTIMIZATION_CANDIDATE_ID"]
assert candidate_selector == "${CONTOSO_CONFIGURATION}"
eval_config = yaml.safe_load(Path("src/agent/eval.yaml").read_text(encoding="utf-8"))
assert eval_config["dataset"]["name"] == "contoso-travel-testing"
assert eval_config["dataset"]["local_uri"] == "../../data/questions/testing.jsonl"
assert eval_config["evaluators"] == [{"name": "contoso-travel-scorecard", "version": "1"}]
assert eval_config["options"]["max_samples"] == 24
assert eval_config["options"]["max_candidates"] == 3
PY

# -----------------------------------------------------------------------------
# Check every shell entry point without executing its cloud operations.
for script in .devcontainer/post-create.sh scripts/*.sh; do
  bash -n "$script"
done

# -----------------------------------------------------------------------------
# Compile every Bicep template into a temporary directory.
bicep_output_dir="$(mktemp -d)"
for template in infra/*.bicep; do
  output="$bicep_output_dir/$(basename "${template%.bicep}").json"
  if command -v az >/dev/null 2>&1; then
    az bicep build --file "$template" --outfile "$output" >/dev/null
  elif command -v bicep >/dev/null 2>&1; then
    bicep build "$template" --outfile "$output" >/dev/null
  elif [[ -x /tmp/bicep ]]; then
    /tmp/bicep build "$template" --outfile "$output" >/dev/null
  else
    printf 'Bicep CLI not found. Rebuild the dev container before retrying.\n' >&2
    printf 'Local validation: NOT READY.\n' >&2
    exit 3
  fi
done
printf 'Local validation: READY.\n'
