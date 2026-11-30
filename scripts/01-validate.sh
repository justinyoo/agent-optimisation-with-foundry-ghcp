#!/usr/bin/env bash
set -euo pipefail

usage() {
  cat <<'EOF'
Run every local check of the Contoso Travel repository. Nothing touches Azure.

Usage: bash scripts/01-validate.sh [--quick] [--skip-tools] [--verbose]

Checks, in order: the tools (the .NET SDK that global.json asks for, Azure CLI
2.93.0 or later, azd and the extensions azure.yaml requires, and PowerShell 7.6
or later on Windows), the azure.yaml, eval.yaml, and main.parameters.json
settings the session scripts rely on, the repository layout and naming rules,
the question sets and fixtures, a Release build and the tests of
ContosoTravel.slnx, a warning-free build of every file-based app in src/scripts
and src/training (into the ignored artifacts/validate/ folder), the syntax of
every bash and PowerShell script, and infra/main.bicep. The checks that need
more than a shell live in src/scripts/validate-repo.cs.

--quick skips the solution build, the tests, and the app builds. --skip-tools
skips the Azure CLI, azd, extension, and PowerShell version checks (CI runners
install those separately); the .NET SDK is still required. Each check
prints one line; --verbose also shows its output, and a failed check always
does. The command reads files and runs local tools only: it creates no Azure
resources and does not sign in. Setup runs it first. Exit codes: 0 READY,
2 bad arguments or a missing or outdated tool, otherwise the exit code of the
failed check.
EOF
}

source "$(dirname "${BASH_SOURCE[0]}")/_common.sh"

quick=false
skip_tools=false
verbose=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --quick) quick=true; shift ;;
    --skip-tools) skip_tools=true; shift ;;
    --verbose) verbose=true; shift ;;
    --help|-h) usage; exit 0 ;;
    *) printf 'Unknown argument: %s\n' "$1" >&2; usage >&2; exit 2 ;;
  esac
done

# Run one check with its output hidden unless it fails or --verbose is set; a failed check stops validation with its
# exit code. Check functions run with errexit off, so they collect their own status.
run_check() {
  local label="$1" output status=0
  shift
  printf '%s...\n' "$label"
  if [[ "$verbose" == true ]]; then
    "$@" || status=$?
  else
    output="$("$@" 2>&1)" || status=$?
    (( status == 0 )) || printf '%s\n' "$output" >&2
  fi
  if (( status != 0 )); then
    printf 'Local validation: NOT READY.\n' >&2
    exit "$status"
  fi
}

check_tools() {
  if ! command -v dotnet >/dev/null 2>&1 || ! dotnet --version >/dev/null 2>&1; then
    printf 'The .NET SDK that global.json asks for is not installed. Install it from https://dotnet.microsoft.com/download, or rebuild the dev container.\n'
    return 2
  fi
  if [[ "$skip_tools" == true ]]; then
    printf 'Skipped the Azure CLI, azd, extension, and PowerShell version checks (--skip-tools).\n'
    return 0
  fi
  contoso_app validate-repo tools
}

# A first build prints its warnings, so every app must build without any. The builds use their own artifacts folder:
# an up-to-date build there was warning-free, which a build left behind by dotnet run is not. They only compile, so
# they copy no package files (SkiaSharp alone would add hundreds of megabytes).
build_apps() {
  local app output status=0
  for app in src/scripts/*.cs src/training/trace-dataset.cs; do
    if output="$(dotnet build "$app" -p:TreatWarningsAsErrors=true -p:CopyLocalLockFileAssemblies=false --artifacts-path artifacts/validate 2>&1)"; then
      printf '%s builds without warnings.\n' "$app"
    else
      printf '%s\n%s does not build without warnings.\n' "$output" "$app"
      status=1
    fi
  done
  return "$status"
}

check_bash_syntax() {
  local script count=0 status=0
  for script in scripts/*.sh infra/hooks/*.sh .devcontainer/post-create.sh; do
    "$BASH" -n "$script" || status=1
    count=$((count + 1))
  done
  printf 'Checked %d bash scripts with bash %s.\n' "$count" "$BASH_VERSION"
  return "$status"
}

check_powershell_syntax() {
  if ! command -v pwsh >/dev/null 2>&1; then
    printf 'Skipped: pwsh is not installed (optional on Linux and macOS).\n'
    return 0
  fi
  pwsh -NoLogo -NoProfile -NonInteractive -Command '
    $failed = 0
    $files = @(Get-ChildItem -Path scripts, infra/hooks -Filter *.ps1 -File | Sort-Object FullName)
    foreach ($file in $files) {
        $tokens = $null
        $errors = $null
        [void][System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors)
        foreach ($problem in $errors) {
            $path = [System.IO.Path]::GetRelativePath($PWD.Path, $file.FullName) -replace "\\", "/"
            Write-Output ("{0}:{1}: {2}" -f $path, $problem.Extent.StartLineNumber, $problem.Message)
            $failed = 1
        }
    }
    Write-Output ("Parsed {0} PowerShell scripts with PowerShell {1}." -f $files.Count, $PSVersionTable.PSVersion)
    exit $failed'
}

# The compiled template goes nowhere; Bicep prints its errors and warnings on stderr.
build_bicep() {
  az bicep build --file infra/main.bicep --stdout >/dev/null
}

run_check 'Checking the tools' check_tools
run_check 'Checking the configuration' contoso_app validate-repo config
run_check 'Checking the repository layout and names' contoso_app validate-repo layout
run_check 'Checking the question sets' contoso_app validate-questions
run_check 'Checking the fixtures' contoso_app validate-fixtures
if [[ "$quick" == true ]]; then
  printf 'Building ContosoTravel.slnx, running the tests, and building the file-based apps... skipped (--quick).\n'
else
  run_check 'Building ContosoTravel.slnx' dotnet build ContosoTravel.slnx -c Release
  run_check 'Running the tests' dotnet test --solution ContosoTravel.slnx -c Release --no-build
  run_check 'Building the file-based apps without warnings' build_apps
fi
run_check 'Checking the bash syntax' check_bash_syntax
run_check 'Checking the PowerShell syntax' check_powershell_syntax
run_check 'Building infra/main.bicep' build_bicep
printf 'Local validation: READY.\n'