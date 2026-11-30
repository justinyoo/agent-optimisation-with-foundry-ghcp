#!/usr/bin/env dotnet
#:package System.CommandLine
#:package YamlDotNet
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _lib/PyYaml.cs
#:include _lib/ToolVersions.cs
#:include _lib/RepositoryChecks.cs

// The local checks of scripts/01-validate that need more than a shell: the toolchain, the configuration the session
// scripts rely on, and the repository layout and naming rules. Reads files and runs local commands (dotnet, az, azd,
// pwsh, git); never signs in, calls Azure, or changes anything.
//
//   dotnet run --file src/scripts/validate-repo.cs -- tools    .NET SDK (global.json), Azure CLI >= 2.93.0, azd and its
//                                                              extensions (azure.yaml requiredVersions), PowerShell >= 7.6
//                                                              on Windows
//   dotnet run --file src/scripts/validate-repo.cs -- config   azure.yaml, src/agent/eval.yaml, infra/main.parameters.json,
//                                                              and the standalone JSON files (RepositoryChecks.Configuration)
//   dotnet run --file src/scripts/validate-repo.cs -- layout   infra/ entries, role GUIDs, bash and PowerShell twins,
//                                                              #Requires lines, bash 3.2 portability, executable bits, and
//                                                              the naming rules (git grep)
//
// Each command prints what it checked to stdout and exits 0, or prints the problems to stderr under "... not ready:"
// and exits 1 (tools: 2, like a missing tool in the session scripts). Bad arguments exit 2.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var command = new RootCommand("Local checks of the toolchain, the configuration, and the repository layout for scripts/01-validate. Read-only.");
foreach (var (name, description, run) in new (string, string, Func<string, int>)[]
{
    ("tools", "The .NET SDK, Azure CLI, Azure Developer CLI and its extensions, and PowerShell meet their minimum versions.", Validation.Tools),
    ("config", "azure.yaml, src/agent/eval.yaml, and infra/main.parameters.json hold the settings the session scripts rely on.", Validation.Config),
    ("layout", "infra/ entries, role GUIDs, script twins, #Requires lines, bash 3.2 portability, executable bits, and naming rules.", Validation.Layout),
})
{
    var rootOption = new Option<DirectoryInfo>("--root") { Description = "Repository root to check (default: this repository).", HelpName = "dir" };
    var subcommand = new Command(name, description) { rootOption };
    subcommand.SetAction(parseResult => run(parseResult.GetValue(rootOption)?.FullName ?? RepositoryPaths.FindRoot()));
    command.Subcommands.Add(subcommand);
}

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    var parseResult = command.Parse(args);
    if (parseResult.Action is ParseErrorAction)
    {
        // Bad arguments print their errors and the help to stderr and exit with 2.
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    return await parseResult.InvokeAsync(
        new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

internal static class Validation
{
    private const string MinimumAzureCli = ">= 2.93.0";
    private const string MinimumPowerShell = ">= 7.6.0";
    private static readonly CliOptions Quick = new() { Timeout = TimeSpan.FromMinutes(2) };

    public static int Tools(string root)
    {
        var lines = new List<string>();
        var problems = new List<string>();
        var options = Quick with { WorkingDirectory = root };
        var required = Read(() => PyYaml.Load(File.ReadAllText(Path.Combine(root, "azure.yaml"))) as JsonObject)?["requiredVersions"] as JsonObject;

        // global.json picks the SDK, so dotnet --version in the repository fails when no matching SDK is installed.
        var sdk = Read(() => JsonNode.Parse(File.ReadAllText(Path.Combine(root, "global.json"))) as JsonObject)?["sdk"] as JsonObject;
        var sdkVersion = Text(sdk?["version"]) ?? "0.0.0";
        var featureBand = sdkVersion.Contains('.') ? sdkVersion[..sdkVersion.LastIndexOf('.')] : sdkVersion;
        Check(
            lines,
            problems,
            ".NET SDK",
            ReadVersion(Run("dotnet", ["--version"], options), out var dotnetError),
            dotnetError,
            $">= {sdkVersion}",
            $"global.json: {sdkVersion}, roll forward {Text(sdk?["rollForward"]) ?? "patch"}",
            $"Install the .NET SDK that global.json asks for ({sdkVersion} or a later {featureBand} feature band): https://dotnet.microsoft.com/download");

        Check(
            lines,
            problems,
            "Azure CLI",
            ReadVersion(Run("az", ["version", "--output", "json"], options), out var azError, json => json?["azure-cli"]),
            azError,
            MinimumAzureCli,
            $"needs {MinimumAzureCli}",
            "Upgrade it: az upgrade (Windows: winget upgrade Microsoft.AzureCLI; macOS: brew upgrade azure-cli)");

        var azdRequirement = Text(required?["azd"]) ?? ">= 0.0.0";
        var azdVersion = ReadVersion(Run("azd", ["version", "--output", "json"], options), out var azdError, json => json?["azd"]?["version"]);
        Check(
            lines,
            problems,
            "Azure Developer CLI",
            azdVersion,
            azdError,
            azdRequirement,
            $"azure.yaml: {azdRequirement}",
            "Upgrade it: https://aka.ms/azd-install (Windows: winget upgrade Microsoft.Azd; macOS: brew upgrade azd)");
        if (azdVersion is not null && required?["extensions"] is JsonObject extensions && extensions.Count > 0)
        {
            var listing = Run("azd", ["extension", "list", "--installed", "--output", "json"], options);
            if ((listing is { Succeeded: true } ? Read(() => JsonNode.Parse(listing.StdOut) as JsonArray) : null) is not { } items)
            {
                problems.Add($"Could not list the installed azd extensions: {(listing is { Succeeded: false } ? listing.FailureMessage() : "azd printed no extension list.")}");
            }
            else
            {
                var installed = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var item in items.OfType<JsonObject>())
                {
                    if (Text(item["id"]) is { } id && Text(item["installedVersion"]) is { Length: > 0 } version)
                    {
                        installed[id] = version;
                    }
                }

                foreach (var (id, rule) in extensions)
                {
                    var requirement = Text(rule) ?? "";
                    if (installed.TryGetValue(id, out var version))
                    {
                        Check(lines, problems, $"azd extension {id}", SemanticVersion.TryParse(version), null, requirement, $"azure.yaml: {requirement}", $"Update it: azd extension update {id}");
                    }
                    else
                    {
                        problems.Add($"The azd extension {id} is not installed (azure.yaml needs {requirement}). Install it: azd extension install {id}");
                    }
                }
            }
        }

        // Every .ps1 starts with #Requires -Version 7.6, so Windows needs PowerShell 7.6; elsewhere it is optional.
        var pwsh = Run("pwsh", ["--version"], options);
        var pwshVersion = ReadVersion(pwsh, out var pwshError);
        if (OperatingSystem.IsWindows())
        {
            Check(lines, problems, "PowerShell", pwshVersion, pwshError, MinimumPowerShell, $"needs {MinimumPowerShell} on Windows", "Install it: winget install Microsoft.PowerShell");
        }
        else
        {
            lines.Add(pwshVersion is null
                ? "PowerShell: not installed (optional on Linux and macOS; the .ps1 scripts are not syntax-checked)"
                : $"PowerShell {pwshVersion} (optional on Linux and macOS; the .ps1 scripts need {MinimumPowerShell})");
        }

        return Report("Tools", lines, problems, failureCode: 2);
    }

    public static int Config(string root)
    {
        var problems = RepositoryChecks.Configuration(root);
        return Report(
            "Configuration",
            [
                "azure.yaml, src/agent/eval.yaml, and infra/main.parameters.json hold the settings the session scripts rely on.",
                $"These JSON files parse: {string.Join(", ", RepositoryChecks.JsonFiles)}.",
            ],
            problems,
            failureCode: 1);
    }

    public static int Layout(string root)
    {
        var lines = new List<string>();
        var problems = new List<string>();
        void Section(string passed, IReadOnlyList<string> found)
        {
            problems.AddRange(found);
            if (found.Count == 0)
            {
                lines.Add(passed);
            }
        }

        Section($"infra/ holds only {string.Join(", ", RepositoryChecks.InfraEntries)}.", RepositoryChecks.InfraRoot(root));
        Section("The app's Bicep files resolve roles by name (no GUID literals).", RepositoryChecks.RoleGuidLiterals(root));
        Section("Every step and azd hook has a bash and a PowerShell script.", RepositoryChecks.ShellPairs(root));
        Section($"Every PowerShell script starts with {RepositoryChecks.RequiresLine}.", RepositoryChecks.PowerShellRequires(root));
        Section("The bash scripts avoid bash 4, GNU-only options, jq, Python, sha256sum, and realpath.", RepositoryChecks.ShellPortability(root));

        var options = Quick with { WorkingDirectory = root };
        var git = Cli.Resolve("git") is null ? null : Run("git", ["rev-parse", "--is-inside-work-tree"], options);
        if (git is not { Succeeded: true })
        {
            lines.Add($"Skipped the executable-bit and naming checks: {(git is null ? "git is not installed" : "this is not a git checkout")}.");
            return Report("Layout", lines, problems, failureCode: 1);
        }

        var modes = Run("git", ["ls-files", "--stage", "-z", "--", "scripts", "infra/hooks", ".devcontainer"], options);
        Section("The shell scripts are executable in git.", modes is { Succeeded: true } ? RepositoryChecks.ExecutableScripts(modes.StdOut) : [$"git ls-files failed: {modes?.FailureMessage()}"]);

        foreach (var rule in RepositoryChecks.NameRules)
        {
            List<string> arguments = ["grep", "-n", "-I", "-z", "--untracked", "-E", "-e", rule.Pattern];
            if (rule.IgnoreCase)
            {
                arguments.Insert(1, "-i");
            }

            // git grep exits 1 when nothing matches.
            var search = Run("git", arguments, options);
            if (search is null || (search.ExitCode is not (0 or 1)) || search.TimedOut)
            {
                problems.Add($"git grep for {rule.Description} failed: {search?.FailureMessage()}");
                continue;
            }

            var result = RepositoryChecks.Names(rule, RepositoryChecks.ParseGrep(search.StdOut));
            Section($"{char.ToUpperInvariant(rule.Description[0])}{rule.Description[1..]} appears only in {string.Join(" and ", rule.Allowed)}.", result.Problems);
            if (result.PendingFiles.Count > 0)
            {
                lines.Add($"  Until their clean-up, {result.PendingFiles.Count} more files may still mention {rule.Description}: {string.Join(", ", result.PendingFiles)}.");
            }

            if (result.ResolvedFiles.Count > 0)
            {
                lines.Add($"  Clean now, so remove them from the rule's pending files in RepositoryChecks.{nameof(RepositoryChecks.NameRules)}: {string.Join(", ", result.ResolvedFiles)}.");
            }
        }

        return Report("Layout", lines, problems, failureCode: 1);
    }

    private static int Report(string what, IReadOnlyList<string> lines, IReadOnlyList<string> problems, int failureCode)
    {
        foreach (var line in lines)
        {
            Console.WriteLine(line);
        }

        if (problems.Count == 0)
        {
            Console.WriteLine($"{what}: ready");
            return 0;
        }

        Console.Out.Flush();
        Console.Error.WriteLine($"{what} not ready:");
        foreach (var problem in problems)
        {
            Console.Error.WriteLine($"- {problem}");
        }

        return failureCode;
    }

    // Adds "<tool> <version> (<rule text>)", or a problem when the tool is missing, unreadable, or too old.
    private static void Check(List<string> lines, List<string> problems, string tool, SemanticVersion? version, string? error, string requirement, string ruleText, string fix)
    {
        if (version is null)
        {
            problems.Add($"{tool}: {error ?? "the version could not be read"}. {fix}");
            return;
        }

        switch (VersionRequirement.IsMetBy(requirement, version))
        {
            case true:
                lines.Add($"{tool} {version} ({ruleText})");
                break;
            case false:
                problems.Add($"{tool} {version} does not meet {requirement}. {fix}");
                break;
            default:
                problems.Add($"{tool}: cannot read the requirement '{requirement}'.");
                break;
        }
    }

    // The version in a command's output (or in one field of its JSON output), or null with the reason.
    private static SemanticVersion? ReadVersion(CliResult? result, out string? error, Func<JsonNode?, JsonNode?>? field = null)
    {
        error = null;
        if (result is null)
        {
            error = "not installed";
            return null;
        }

        if (!result.Succeeded)
        {
            error = result.FailureMessage();
            return null;
        }

        var text = field is null ? result.StdOut : Text(field(Read(() => JsonNode.Parse(result.StdOut))));
        var version = SemanticVersion.TryParse(text);
        if (version is null)
        {
            error = $"no version in the output of {result.Command}";
        }

        return version;
    }

    private static CliResult? Run(string command, IEnumerable<string> arguments, CliOptions options)
    {
        try
        {
            return Cli.Run(command, arguments, options);
        }
        catch (CommandNotFoundException)
        {
            return null;
        }
    }

    private static T? Read<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is JsonException or IOException or YamlDotNet.Core.YamlException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
