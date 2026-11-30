#!/usr/bin/env bash
set -euo pipefail

usage() {
    cat <<'EOF'
Configure the Contoso Travel Codespaces/dev-container workspace.

Usage: .devcontainer/post-create.sh

Checks the container toolchain (git, gh, az, azd, dotnet, and PowerShell 7.6 or
later), installs or updates the azd extensions that azure.yaml lists under
requiredVersions, restores ContosoTravel.slnx, and runs
`bash scripts/01-validate.sh --quick`, so a broken toolchain shows up when the
container is created. It does not authenticate, create cloud resources, deploy,
or delete anything.
EOF
}

if [[ "${1:-}" == "--help" || "${1:-}" == "-h" ]]; then
    usage
    exit 0
fi

# Run every setup step from the repository root, regardless of the caller's directory.
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

# Fail early when the dev container is missing a required command.
required_commands=(git gh az azd dotnet pwsh)
missing_commands=()

for command_name in "${required_commands[@]}"; do
    if ! command -v "$command_name" >/dev/null 2>&1; then
        missing_commands+=("$command_name")
    fi
done

if (( ${#missing_commands[@]} > 0 )); then
    printf 'Missing required commands: %s\n' "${missing_commands[*]}" >&2
    printf 'Rebuild the dev container before retrying.\n' >&2
    exit 1
fi

# Every PowerShell script starts with #Requires -Version 7.6.
if ! pwsh -NoLogo -NoProfile -NonInteractive -Command \
    '$v = $PSVersionTable.PSVersion; if ($v.Major -lt 7 -or ($v.Major -eq 7 -and $v.Minor -lt 6)) { exit 1 }'; then
    printf 'PowerShell 7.6 or later is required; found %s.\n' "$(pwsh --version)" >&2
    printf 'Rebuild the dev container before retrying.\n' >&2
    exit 1
fi

# Print the IDs that azure.yaml lists under requiredVersions.extensions, one per line. This reads only that block,
# written as azd writes it (one "<id>: '<requirement>'" line per extension); 01-validate checks the versions.
required_azd_extensions() {
    local line indent in_required=false extensions_indent=-1 cr=$'\r'
    local skip_pattern='^[[:space:]]*(#|$)'
    local required_pattern='^requiredVersions:[[:space:]]*(#.*)?$'
    local extensions_pattern='^[[:space:]]+extensions:[[:space:]]*(#.*)?$'
    local key_pattern="^[[:space:]]+[\"']?([A-Za-z0-9._-]+)[\"']?[[:space:]]*:"
    while IFS= read -r line || [[ -n "$line" ]]; do
        line="${line%"$cr"}"
        if [[ "$line" =~ $skip_pattern ]]; then
            continue
        fi
        indent="${line%%[![:space:]]*}"
        if [[ -z "$indent" ]]; then
            in_required=false
            if [[ "$line" =~ $required_pattern ]]; then
                in_required=true
            fi
            extensions_indent=-1
        elif [[ "$in_required" != true ]]; then
            continue
        elif (( extensions_indent < 0 )); then
            if [[ "$line" =~ $extensions_pattern ]]; then
                extensions_indent=${#indent}
            fi
        elif (( ${#indent} <= extensions_indent )); then
            in_required=false
        elif [[ "$line" =~ $key_pattern ]]; then
            printf '%s\n' "${BASH_REMATCH[1]}"
        fi
    done < azure.yaml
}

azd_extensions=()
while IFS= read -r extension_id; do
    azd_extensions+=("$extension_id")
done < <(required_azd_extensions)

if (( ${#azd_extensions[@]} == 0 )); then
    printf 'Could not read requiredVersions.extensions from azure.yaml.\n' >&2
    exit 1
fi

# Install each extension, then update it: install skips an extension that is already installed.
printf 'Installing or updating the azd extensions that azure.yaml requires: %s\n' "${azd_extensions[*]}"
for extension_id in "${azd_extensions[@]}"; do
    azd extension install "$extension_id" --no-prompt
    azd extension update "$extension_id" --no-prompt
done

printf 'Restoring ContosoTravel.slnx...\n'
dotnet restore ContosoTravel.slnx

# The quick validation checks the tool versions (the .NET SDK for global.json, Azure CLI, azd and the extensions
# above), the configuration, the repository layout, the data, the script syntax, and infra/main.bicep.
bash scripts/01-validate.sh --quick

printf '\nContoso Travel development environment ready.\n'
printf 'Authenticate before cloud work: az login --use-device-code && azd auth login\n'
printf 'Start the Microsoft Learn and Foundry MCP servers from .vscode/mcp.json.\n'
