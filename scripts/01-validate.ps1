#Requires -Version 7.6
<#
.SYNOPSIS
  Run every local check of the Contoso Travel repository. Nothing touches Azure.
.DESCRIPTION
  The PowerShell twin of scripts/01-validate.sh. Run it with: pwsh -File scripts/01-validate.ps1 -Help
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [switch] $Quick,
    [switch] $SkipTools,
    [switch] $Help,
    [Parameter(ValueFromRemainingArguments)] [string[]] $UnknownArguments
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$usage = @'
Run every local check of the Contoso Travel repository. Nothing touches Azure.

Usage: pwsh -File scripts/01-validate.ps1 [-Quick] [-SkipTools] [-Verbose]

Checks, in order: the tools (the .NET SDK that global.json asks for, Azure CLI
2.93.0 or later, azd and the extensions azure.yaml requires, and PowerShell 7.6
or later on Windows), the azure.yaml, eval.yaml, and main.parameters.json
settings the session scripts rely on, the repository layout and naming rules,
the question sets and fixtures, a Release build and the tests of
ContosoTravel.slnx, a warning-free build of every file-based app in src/scripts
and src/training (into the ignored artifacts/validate/ folder), the syntax of
every bash and PowerShell script, and infra/main.bicep. The checks that need
more than a shell live in src/scripts/validate-repo.cs.

-Quick skips the solution build, the tests, and the app builds. -SkipTools
skips the Azure CLI, azd, extension, and PowerShell version checks (CI runners
install those separately); the .NET SDK is still required. Each check
prints one line; -Verbose also shows its output, and a failed check always
does. The command reads files and runs local tools only: it creates no Azure
resources and does not sign in. Setup runs it first. Exit codes: 0 READY,
2 bad arguments or a missing or outdated tool, otherwise the exit code of the
failed check.
'@
if ($Help) {
    Write-Host $usage
    exit 0
}
if ($UnknownArguments) {
    [Console]::Error.WriteLine("Unknown argument: $($UnknownArguments[0])")
    [Console]::Error.WriteLine($usage)
    exit 2
}

. (Join-Path $PSScriptRoot '_common.ps1')
try {
    $verboseOutput = [bool]$PSBoundParameters['Verbose']

    # Runs one check with its output hidden unless it fails or -Verbose is set; a failed check stops validation with its
    # exit code. A check fails when it throws or leaves a nonzero $LASTEXITCODE.
    function Invoke-Check {
        param([Parameter(Mandatory)] [string] $Label, [Parameter(Mandatory)] [scriptblock] $Action)
        Write-Host "$Label..."
        $global:LASTEXITCODE = 0
        $output = [System.Collections.Generic.List[string]]::new()
        try {
            if ($verboseOutput) {
                & $Action 2>&1 | ForEach-Object { "$_" } | Out-Host
            }
            else {
                & $Action *>&1 | ForEach-Object { $output.Add("$_") }
            }
            $status = $global:LASTEXITCODE
        }
        catch {
            $status = if ($global:LASTEXITCODE) { $global:LASTEXITCODE } else { 1 }
            $output.Add($_.Exception.Message)
        }
        if ($status -ne 0) {
            foreach ($line in $output) {
                [Console]::Error.WriteLine($line)
            }
            [Console]::Error.WriteLine('Local validation: NOT READY.')
            exit $status
        }
    }

    # The repository-relative path of a file, with /.
    function Get-RelativePath {
        param([Parameter(Mandatory)] [string] $Path)
        [System.IO.Path]::GetRelativePath($RepoRoot, $Path) -replace '\\', '/'
    }

    # Git Bash on Windows; the bash.exe of WSL in System32 or WindowsApps runs Linux instead, so it does not count.
    function Find-Bash {
        if ($IsWindows) {
            $gitBash = Join-Path $env:ProgramFiles 'Git\bin\bash.exe'
            if (Test-Path -LiteralPath $gitBash) {
                return $gitBash
            }
        }
        Get-Command bash -CommandType Application -All -ErrorAction SilentlyContinue |
            Where-Object { -not $IsWindows -or $_.Source -notmatch '\\(System32|WindowsApps)\\' } |
            Select-Object -First 1 -ExpandProperty Source
    }

    Invoke-Check 'Checking the tools' {
        $PSNativeCommandUseErrorActionPreference = $false
        $hasSdk = $false
        if (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue) {
            dotnet --version *> $null
            $hasSdk = $LASTEXITCODE -eq 0
        }
        if (-not $hasSdk) {
            'The .NET SDK that global.json asks for is not installed. Install it from https://dotnet.microsoft.com/download, or rebuild the dev container.'
            $global:LASTEXITCODE = 2
            return
        }
        if ($SkipTools) {
            'Skipped the Azure CLI, azd, extension, and PowerShell version checks (-SkipTools).'
            return
        }
        Invoke-ContosoApp validate-repo @('tools')
    }
    Invoke-Check 'Checking the configuration' { Invoke-ContosoApp validate-repo @('config') }
    Invoke-Check 'Checking the repository layout and names' { Invoke-ContosoApp validate-repo @('layout') }
    Invoke-Check 'Checking the question sets' { Invoke-ContosoApp validate-questions }
    Invoke-Check 'Checking the fixtures' { Invoke-ContosoApp validate-fixtures }
    if ($Quick) {
        Write-Host 'Building ContosoTravel.slnx, running the tests, and building the file-based apps... skipped (-Quick).'
    }
    else {
        Invoke-Check 'Building ContosoTravel.slnx' { dotnet build ContosoTravel.slnx -c Release }
        Invoke-Check 'Running the tests' { dotnet test --solution ContosoTravel.slnx -c Release --no-build }
        # A first build prints its warnings, so every app must build without any. The builds use their own artifacts
        # folder: an up-to-date build there was warning-free, which a build left behind by dotnet run is not. They only
        # compile, so they copy no package files (SkiaSharp alone would add hundreds of megabytes).
        Invoke-Check 'Building the file-based apps without warnings' {
            $PSNativeCommandUseErrorActionPreference = $false
            $status = 0
            $apps = @(Get-ChildItem -Path src/scripts -Filter *.cs -File | Sort-Object Name) + @(Get-Item -LiteralPath src/training/trace-dataset.cs)
            foreach ($app in $apps) {
                $path = Get-RelativePath $app.FullName
                $output = dotnet build $path -p:TreatWarningsAsErrors=true -p:CopyLocalLockFileAssemblies=false --artifacts-path artifacts/validate 2>&1
                if ($LASTEXITCODE -eq 0) {
                    "$path builds without warnings."
                }
                else {
                    $output | ForEach-Object { "$_" }
                    "$path does not build without warnings."
                    $status = 1
                }
            }
            $global:LASTEXITCODE = $status
        }
    }
    Invoke-Check 'Checking the bash syntax' {
        $bash = Find-Bash
        if (-not $bash) {
            'Skipped: bash is not installed (on Windows, Git for Windows provides Git Bash).'
            return
        }
        $PSNativeCommandUseErrorActionPreference = $false
        $status = 0
        $scripts = @(Get-ChildItem -Path scripts, infra/hooks -Filter *.sh -File | Sort-Object FullName) + @(Get-Item -LiteralPath .devcontainer/post-create.sh)
        foreach ($script in $scripts) {
            & $bash -n (Get-RelativePath $script.FullName)
            if ($LASTEXITCODE -ne 0) {
                $status = 1
            }
        }
        "Checked $($scripts.Count) bash scripts with bash $(& $bash -c 'printf %s "$BASH_VERSION"')."
        $global:LASTEXITCODE = $status
    }
    Invoke-Check 'Checking the PowerShell syntax' {
        $status = 0
        $files = @(Get-ChildItem -Path scripts, infra/hooks -Filter *.ps1 -File | Sort-Object FullName)
        foreach ($file in $files) {
            $tokens = $null
            $errors = $null
            [void][System.Management.Automation.Language.Parser]::ParseFile($file.FullName, [ref]$tokens, [ref]$errors)
            foreach ($problem in $errors) {
                '{0}:{1}: {2}' -f (Get-RelativePath $file.FullName), $problem.Extent.StartLineNumber, $problem.Message
                $status = 1
            }
        }
        "Parsed $($files.Count) PowerShell scripts with PowerShell $($PSVersionTable.PSVersion)."
        $global:LASTEXITCODE = $status
    }
    # The compiled template goes nowhere; Bicep prints its errors and warnings on stderr.
    Invoke-Check 'Building infra/main.bicep' { az bicep build --file infra/main.bicep --stdout | Out-Null }
    Write-Host 'Local validation: READY.'
}
finally {
    Pop-Location
}
