// Local repository checks for src/scripts/validate-repo.cs: `#:include _lib/RepositoryChecks.cs` with _lib/PyYaml.cs
// (its YamlDotNet `#:package` and ContosoTravel.Agent.Tools `#:project` directives) and _common/Cli.cs.
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace ContosoTravel.Scripts;

/// <summary>One line that <c>git grep</c> matched.</summary>
/// <param name="Path">The repository-relative path, with <c>/</c>.</param>
/// <param name="Line">The 1-based line number.</param>
/// <param name="Text">The line.</param>
public sealed record GrepMatch(string Path, int Line, string Text);

/// <summary>
/// Text that may appear only in some files: <see cref="Pattern"/> is a <c>git grep</c> pattern (extended regular
/// expression), and a match is allowed when its path equals or starts with one of <see cref="Allowed"/>.
/// </summary>
/// <param name="Description">What the pattern finds, for messages.</param>
/// <param name="Pattern">The pattern.</param>
/// <param name="IgnoreCase">Match regardless of case.</param>
/// <param name="Allowed">Paths and folders where the text may stay.</param>
/// <param name="Pending">Files that still hold the text until a later migration step rewrites or deletes them.</param>
public sealed record NameRule(string Description, string Pattern, bool IgnoreCase, IReadOnlyList<string> Allowed, IReadOnlySet<string> Pending);

/// <summary>What a <see cref="NameRule"/> found.</summary>
/// <param name="Problems">Matches outside the allowed and pending files.</param>
/// <param name="PendingFiles">Pending files that still match.</param>
/// <param name="ResolvedFiles">Pending files that no longer match, so they can leave the pending list.</param>
public sealed record NameRuleResult(IReadOnlyList<string> Problems, IReadOnlyList<string> PendingFiles, IReadOnlyList<string> ResolvedFiles);

/// <summary>
/// The static checks of <c>scripts/01-validate</c>: the configuration that <c>azure.yaml</c>, <c>src/agent/eval.yaml</c>,
/// and <c>infra/main.parameters.json</c> must keep, and the repository layout and naming rules. Each check returns its
/// problems as sentences; an empty list means the check passed.
/// </summary>
public static partial class RepositoryChecks
{
    /// <summary>The only entries directly under <c>infra/</c>; folders end with <c>/</c>. Hidden entries are ignored.</summary>
    public static IReadOnlyList<string> InfraEntries { get; } =
        ["README.md", "abbreviations.json", "hooks/", "main.bicep", "main.parameters.json", "modules/", "resources.bicep"];

    /// <summary>The app's own Bicep files, which resolve roles by name and so never hold a role GUID.</summary>
    public static IReadOnlyList<string> RoleNameTemplates { get; } =
        ["infra/main.bicep", "infra/resources.bicep", "infra/modules/platform-roles.bicep", "infra/modules/fetch-container-image.bicep", "infra/modules/web-*.bicep"];

    /// <summary>The model deployments and capacities of <c>infra/main.parameters.json</c>.</summary>
    public static IReadOnlyDictionary<string, int> ModelCapacities { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["gpt-5.4"] = 300,
        ["gpt-5.4-mini"] = 300,
        ["gpt-4.1-mini"] = 100,
        ["model-router"] = 300,
        ["insights-judge"] = 500,
    };

    /// <summary>Standalone JSON files that must parse.</summary>
    public static IReadOnlyList<string> JsonFiles { get; } =
        [".devcontainer/devcontainer.json", ".vscode/mcp.json", "data/scorecard.json", "data/scorecard-guidance.json", "data/model-prices.json", "data/fine-tuning-review.json"];

    /// <summary>The first line of every PowerShell script: Windows PowerShell 5.1 and PowerShell 7.4 and 7.5 refuse to run it.</summary>
    public const string RequiresLine = "#Requires -Version 7.6";

    /// <summary>
    /// The naming rules: the session code stays only in the root README.md and its Korean translation, README.ko.md, where it
    /// is part of the upstream repository's name.
    /// The patterns are built from parts so that this file does not match them.
    /// </summary>
    public static IReadOnlyList<NameRule> NameRules { get; } =
    [
        new("the session code", "brk" + "330", IgnoreCase: true, ["README.md", "README.ko.md"], new HashSet<string>()),
        new("the old customer name", "cal" + "dova", IgnoreCase: true, [], new HashSet<string>()),
        new(
            "an old script path",
            "infra" + "/([0-9][0-9]-|_common|preflight|deploy-supplemental|switch-agent-version|supplemental\\.bicep)",
            IgnoreCase: false,
            [],
            new HashSet<string>()),
    ];

    private static readonly (Regex Pattern, string Problem)[] ShellPitfalls =
    [
        (new(@"\b(declare|local|typeset)\s+-[a-zA-Z]*A"), "an associative array, which needs bash 4"),
        (new(@"\b(declare|local|typeset)\s+-[a-zA-Z]*n\b"), "a nameref, which needs bash 4.3"),
        (new(@"\b(mapfile|readarray)\b"), "mapfile or readarray, which need bash 4; use a while read loop"),
        (new(@"\$\{[#!]?[A-Za-z_][A-Za-z0-9_]*(\[[^\]]*\])?(\^|,)"), "case conversion, which needs bash 4; use tr"),
        (new(@"&>>"), "&>>, which needs bash 4"),
        (new(@"(^|[^|])\|&"), "|&, which needs bash 4"),
        (new(@"\$\{[A-Za-z_][A-Za-z0-9_]*\[-[0-9]+\]\}"), "a negative array index, which needs bash 4.3"),
        (new(@"\$\{[A-Za-z_][A-Za-z0-9_]*(\[[^\]]*\])?@[QEPAaKkUuL]\}"), "a ${var@...} transformation, which needs bash 4.4"),
        (new(@"(^|[\s;&|(`/])(jq|python3?|sha256sum|realpath)(\s|$|;|\))"), "jq, Python, sha256sum, or realpath, which the toolchain does not include; read values with az --query or a src/scripts app"),
        (new(@"\bsed\s+-[a-zA-Z]*i"), "sed -i, which GNU and BSD sed read differently"),
        (new(@"\breadlink\s+-f\b"), "readlink -f, which is GNU-only"),
        (new(@"\bgrep\s+-[a-zA-Z]*P"), "grep -P, which is GNU-only"),
        (new(@"\bdate\s+(-[a-zA-Z]*d\b|--date)"), "date -d, which is GNU-only"),
        (new(@"\bstat\s+-c\b"), "stat -c, which is GNU-only"),
        (new(@"\bbase64\s+-w"), "base64 -w, which is GNU-only"),
    ];

    /// <summary>
    /// The settings the session scripts rely on: the services, hooks, and Docker builds of <c>azure.yaml</c> (and no
    /// <c>workflows</c>), the model capacities of <c>infra/main.parameters.json</c>, the dataset, scorecard, and limits of
    /// <c>src/agent/eval.yaml</c>, and the standalone JSON files.
    /// </summary>
    public static IReadOnlyList<string> Configuration(string root)
    {
        var problems = new List<string>();
        if (ReadYaml(root, "azure.yaml", problems) is JsonObject manifest)
        {
            CheckManifest(root, manifest, problems);
        }

        if (ReadJson(root, "infra/main.parameters.json", problems) is JsonObject parameters)
        {
            var capacities = new Dictionary<string, int>(StringComparer.Ordinal);
            if (Get(parameters, "parameters", "deployments", "value") is JsonArray deployments)
            {
                foreach (var deployment in deployments)
                {
                    if (Text(Get(deployment, "name")) is { } name && Get(deployment, "sku", "capacity") is JsonValue capacity && capacity.TryGetValue(out int value))
                    {
                        capacities[name] = value;
                    }
                }
            }

            if (capacities.Count != ModelCapacities.Count || capacities.Any(pair => !ModelCapacities.TryGetValue(pair.Key, out var expected) || expected != pair.Value))
            {
                problems.Add(
                    $"infra/main.parameters.json: the model deployments should be {Describe(ModelCapacities)}; found {Describe(capacities)}.");
            }
        }

        if (ReadYaml(root, "src/agent/eval.yaml", problems) is JsonObject evaluation)
        {
            Expect(problems, "src/agent/eval.yaml", "dataset.name", Get(evaluation, "dataset", "name"), "contoso-travel-testing");
            Expect(problems, "src/agent/eval.yaml", "dataset.local_uri", Get(evaluation, "dataset", "local_uri"), "../../data/questions/testing.jsonl");
            // Step 06 creates version '1' in a fresh environment; after deliberately creating a newer scorecard version,
            // you point eval.yaml at it (build-scorecard says so), so any quoted version number is accepted.
            if (Get(evaluation, "evaluators") is not JsonArray { Count: 1 } evaluators
                || evaluators[0] is not JsonObject { Count: 2 } scorecard
                || Text(Get(scorecard, "name")) != "contoso-travel-scorecard"
                || Text(Get(scorecard, "version")) is not { Length: > 0 } version
                || version[0] == '0'
                || !version.All(char.IsAsciiDigit))
            {
                problems.Add(
                    "src/agent/eval.yaml: evaluators should be one scorecard, [{\"name\":\"contoso-travel-scorecard\",\"version\":\"<number>\"}] with a quoted version number such as '1'; "
                    + $"found {Get(evaluation, "evaluators")?.ToJsonString() ?? "nothing"}.");
            }

            Expect(problems, "src/agent/eval.yaml", "options.max_samples", Get(evaluation, "options", "max_samples"), 24);
            Expect(problems, "src/agent/eval.yaml", "options.max_candidates", Get(evaluation, "options", "max_candidates"), 4);
        }

        foreach (var file in JsonFiles)
        {
            ReadJson(root, file, problems);
        }

        return problems;
    }

    /// <summary>Entries directly under <c>infra/</c> other than <see cref="InfraEntries"/>, and missing ones.</summary>
    public static IReadOnlyList<string> InfraRoot(string root)
    {
        var folder = Path.Combine(root, "infra");
        if (!Directory.Exists(folder))
        {
            return ["infra/ does not exist."];
        }

        var entries = Directory.EnumerateFileSystemEntries(folder)
            .Select(path => Path.GetFileName(path) + (Directory.Exists(path) ? "/" : ""))
            .Where(name => !name.StartsWith('.'))
            .ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();
        var extra = entries.Except(InfraEntries, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (extra.Count > 0)
        {
            problems.Add(
                $"infra/ holds only {string.Join(", ", InfraEntries)}; move or delete {string.Join(", ", extra.Select(name => "infra/" + name))} "
                + "(Bicep modules go in infra/modules/, azd hooks in infra/hooks/, session scripts in scripts/).");
        }

        var missing = InfraEntries.Except(entries, StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            problems.Add($"infra/ is missing {string.Join(", ", missing.Select(name => "infra/" + name))}.");
        }

        return problems;
    }

    /// <summary>GUID literals in <see cref="RoleNameTemplates"/>: roles are resolved by name with <c>roleDefinitions()</c>.</summary>
    public static IReadOnlyList<string> RoleGuidLiterals(string root)
    {
        var problems = new List<string>();
        foreach (var file in Expand(root, RoleNameTemplates))
        {
            var lines = File.ReadAllLines(Path.Combine(root, file));
            for (var i = 0; i < lines.Length; i++)
            {
                if (GuidPattern().IsMatch(lines[i]))
                {
                    problems.Add($"{file}:{i + 1} holds a GUID literal; resolve roles by name with roleDefinitions('<role name>').id.");
                }
            }
        }

        return problems;
    }

    /// <summary>
    /// Shell scripts without their twin: <c>scripts/NN-*</c>, <c>scripts/_common</c>, <c>scripts/preflight</c>, and every
    /// azd hook in <c>infra/hooks/</c> need both a <c>.sh</c> and a <c>.ps1</c> file.
    /// </summary>
    public static IReadOnlyList<string> ShellPairs(string root)
    {
        var problems = new List<string>();
        foreach (var (folder, pattern) in new[] { ("scripts", PairedScriptPattern()), ("infra/hooks", AnyScriptPattern()) })
        {
            var directory = Path.Combine(root, folder);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var names = Directory.EnumerateFiles(directory).Select(Path.GetFileName).OfType<string>().Where(name => pattern.IsMatch(name)).ToHashSet(StringComparer.Ordinal);
            foreach (var name in names.Order(StringComparer.Ordinal))
            {
                var twin = Path.ChangeExtension(name, name.EndsWith(".sh", StringComparison.Ordinal) ? ".ps1" : ".sh");
                if (!names.Contains(twin))
                {
                    problems.Add($"{folder}/{name} has no twin {folder}/{twin}; every step needs a bash and a PowerShell script.");
                }
            }
        }

        return problems;
    }

    /// <summary>PowerShell scripts in <c>scripts/</c> and <c>infra/hooks/</c> whose first line is not <see cref="RequiresLine"/>.</summary>
    public static IReadOnlyList<string> PowerShellRequires(string root)
    {
        var problems = new List<string>();
        foreach (var file in ScriptFiles(root, "*.ps1"))
        {
            var firstLine = File.ReadLines(Path.Combine(root, file), Encoding.UTF8).FirstOrDefault()?.TrimStart('\uFEFF').TrimEnd() ?? "";
            if (firstLine != RequiresLine)
            {
                problems.Add($"{file}: line 1 must be {RequiresLine}; found '{firstLine}'.");
            }
        }

        return problems;
    }

    /// <summary>
    /// bash 4 features and GNU-only options in <c>scripts/*.sh</c> and <c>infra/hooks/*.sh</c>, which must run on the
    /// bash 3.2 and BSD tools of macOS, and the tools the scripts no longer use (jq, Python, sha256sum, realpath).
    /// Whole-line comments are skipped.
    /// </summary>
    public static IReadOnlyList<string> ShellPortability(string root)
    {
        var problems = new List<string>();
        foreach (var file in ScriptFiles(root, "*.sh"))
        {
            problems.AddRange(ShellPortability(file, File.ReadAllLines(Path.Combine(root, file))));
        }

        return problems;
    }

    /// <summary>The portability problems of one script's lines; see <see cref="ShellPortability(string)"/>.</summary>
    public static IEnumerable<string> ShellPortability(string file, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith('#'))
            {
                continue;
            }

            foreach (var (pattern, problem) in ShellPitfalls)
            {
                if (pattern.IsMatch(lines[i]))
                {
                    yield return $"{file}:{i + 1} uses {problem}.";
                }
            }
        }
    }

    /// <summary>
    /// Shell scripts that git does not mark executable (azd and the session run them directly on macOS and Linux), from
    /// <c>git ls-files -s</c> output. Only <c>scripts/_common.sh</c>, which the other scripts source, may stay 100644.
    /// </summary>
    public static IReadOnlyList<string> ExecutableScripts(string lsFilesOutput)
    {
        ArgumentNullException.ThrowIfNull(lsFilesOutput);
        var problems = new List<string>();
        foreach (var entry in lsFilesOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // "<mode> <object> <stage>\t<path>"
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            if (tab < 0)
            {
                continue;
            }

            var path = entry[(tab + 1)..];
            if (path.EndsWith(".sh", StringComparison.Ordinal) && path != "scripts/_common.sh" && !entry.StartsWith("100755 ", StringComparison.Ordinal))
            {
                problems.Add($"{path} is not executable in git; run: git update-index --chmod=+x {path}");
            }
        }

        return problems;
    }

    /// <summary>
    /// Sorts what <c>git grep</c> found for <paramref name="rule"/>: matches outside its allowed and pending files are
    /// problems, and pending files are listed as still pending or as resolved.
    /// </summary>
    public static NameRuleResult Names(NameRule rule, IEnumerable<GrepMatch> matches)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(matches);
        var problems = new List<string>();
        var pending = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var match in matches)
        {
            if (rule.Allowed.Any(allowed => allowed.EndsWith('/') ? match.Path.StartsWith(allowed, StringComparison.Ordinal) : match.Path == allowed))
            {
                continue;
            }

            if (rule.Pending.Contains(match.Path))
            {
                pending.Add(match.Path);
                continue;
            }

            var text = match.Text.Trim();
            problems.Add($"{match.Path}:{match.Line} mentions {rule.Description}: {(text.Length > 100 ? text[..100] + "..." : text)}");
        }

        return new NameRuleResult(problems, [.. pending], [.. rule.Pending.Except(pending).Order(StringComparer.Ordinal)]);
    }

    /// <summary>Reads <c>git grep -n -z</c> output (<c>path\0line\0text</c> per line).</summary>
    public static IReadOnlyList<GrepMatch> ParseGrep(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var matches = new List<GrepMatch>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\0', 3);
            if (parts.Length == 3 && int.TryParse(parts[1], out var number))
            {
                matches.Add(new GrepMatch(parts[0], number, parts[2]));
            }
        }

        return matches;
    }

    private static void CheckManifest(string root, JsonObject manifest, List<string> problems)
    {
        const string Manifest = "azure.yaml";
        Expect(problems, Manifest, "name", Get(manifest, "name"), "contoso-travel");
        Expect(problems, Manifest, "infra", Get(manifest, "infra"), new JsonObject { ["provider"] = "bicep", ["path"] = "infra" });
        if (manifest.ContainsKey("workflows"))
        {
            problems.Add("azure.yaml: remove workflows; azd 1.40.0 fails a custom up workflow next to the azure.ai.project and azure.ai.agent hosts.");
        }

        var services = Get(manifest, "services") as JsonObject;
        var serviceNames = services?.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToList() ?? [];
        if (!serviceNames.SequenceEqual(["ai-project", "contoso-travel", "web"]))
        {
            problems.Add($"azure.yaml: services should be ai-project, contoso-travel, and web; found {(serviceNames.Count == 0 ? "none" : string.Join(", ", serviceNames))}.");
        }

        Expect(problems, Manifest, "services.ai-project", Get(services, "ai-project"), new JsonObject { ["host"] = "azure.ai.project" });
        var agent = Get(services, "contoso-travel");
        var web = Get(services, "web");

        // Both images build remotely with ACR Tasks (the default) or, on a subscription that runs on credits, locally
        // with Docker: the agent's remoteBuild sets the value both services must use.
        var remoteBuild = Get(agent, "docker", "remoteBuild") is not JsonValue build || build.GetValueKind() != JsonValueKind.False;
        Expect(problems, Manifest, "services.contoso-travel.host", Get(agent, "host"), "azure.ai.agent");
        Expect(problems, Manifest, "services.contoso-travel.language", Get(agent, "language"), "docker");
        Expect(problems, Manifest, "services.contoso-travel.docker", Get(agent, "docker"), Docker("../..", remoteBuild));
        Expect(problems, Manifest, "services.contoso-travel.env.OPTIMIZATION_CANDIDATE_ID", Get(agent, "env", "OPTIMIZATION_CANDIDATE_ID"), "${CONTOSO_CONFIGURATION}");
        Expect(problems, Manifest, "services.contoso-travel.env.CONTOSO_TOOLSET", Get(agent, "env", "CONTOSO_TOOLSET"), "${CONTOSO_TOOLSET}");
        Expect(problems, Manifest, "services.web.project", Get(web, "project"), "src/web/ContosoTravel.Web");
        Expect(problems, Manifest, "services.web.host", Get(web, "host"), "containerapp");
        Expect(problems, Manifest, "services.web.language", Get(web, "language"), "docker");
        Expect(problems, Manifest, "services.web.docker", Get(web, "docker"), Docker("../../..", remoteBuild));
        if (web is JsonObject webService && webService.ContainsKey("env"))
        {
            problems.Add("azure.yaml: remove services.web.env; Bicep owns the portal's settings, and azd deploy would overwrite them.");
        }

        // The session needs these five hooks; every hook, these and any other, runs a bash script on POSIX and its
        // PowerShell twin on Windows.
        foreach (var required in (string[])["hooks.preprovision", "hooks.postprovision", "hooks.postup", "hooks.predown", "services.contoso-travel.hooks.postdeploy"])
        {
            if (Get(manifest, required.Split('.')) is null)
            {
                problems.Add($"azure.yaml: {required} is missing.");
            }
        }

        var hooks = new List<(string Name, string Folder, JsonNode? Hook)>();
        foreach (var (name, hook) in Get(manifest, "hooks") as JsonObject ?? [])
        {
            hooks.Add(($"hooks.{name}", ".", hook));
        }

        foreach (var (serviceName, service) in services ?? [])
        {
            foreach (var (name, hook) in Get(service, "hooks") as JsonObject ?? [])
            {
                hooks.Add(($"services.{serviceName}.hooks.{name}", Text(Get(service, "project")) ?? ".", hook));
            }
        }

        foreach (var (name, folder, hook) in hooks)
        {
            foreach (var (platform, shell, extension) in (ReadOnlySpan<(string, string, string)>)[("posix", "sh", ".sh"), ("windows", "pwsh", ".ps1")])
            {
                var run = Text(Get(hook, platform, "run"));
                if (Text(Get(hook, platform, "shell")) != shell || run is null || !run.EndsWith(extension, StringComparison.Ordinal))
                {
                    problems.Add($"azure.yaml: {name}.{platform} should run a {extension} script with shell {shell}; found shell {Text(Get(hook, platform, "shell")) ?? "none"}, run {run ?? "none"}.");
                }
                else if (!File.Exists(Path.GetFullPath(Path.Combine(root, folder, run))))
                {
                    var missing = Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(root, folder, run))).Replace('\\', '/');
                    problems.Add($"azure.yaml: {name}.{platform} runs {missing}, which does not exist.");
                }
            }
        }
    }

    private static JsonObject Docker(string context, bool remoteBuild) => new() { ["path"] = "Dockerfile", ["context"] = context, ["remoteBuild"] = remoteBuild };

    private static void Expect(List<string> problems, string file, string where, JsonNode? actual, JsonNode expected)
    {
        if (!Same(actual, expected))
        {
            problems.Add($"{file}: {where} should be {expected.ToJsonString()}; found {actual?.ToJsonString() ?? "nothing"}.");
        }
    }

    // Python's == for the JSON-shaped values yaml.safe_load and json.loads return: objects ignore key order.
    private static bool Same(JsonNode? actual, JsonNode? expected) => (actual, expected) switch
    {
        (null, null) => true,
        (JsonObject a, JsonObject e) => a.Count == e.Count && e.All(pair => a.TryGetPropertyValue(pair.Key, out var value) && Same(value, pair.Value)),
        (JsonArray a, JsonArray e) => a.Count == e.Count && a.Zip(e).All(pair => Same(pair.First, pair.Second)),
        (JsonValue a, JsonValue e) => a.ToJsonString() == e.ToJsonString(),
        _ => false,
    };

    private static JsonNode? ReadYaml(string root, string file, List<string> problems)
    {
        var path = Path.Combine(root, file);
        if (!File.Exists(path))
        {
            problems.Add($"{file} does not exist.");
            return null;
        }

        try
        {
            var data = PyYaml.Load(File.ReadAllText(path, Encoding.UTF8));
            if (data is not JsonObject)
            {
                problems.Add($"{file} is not a YAML mapping.");
            }

            return data;
        }
        catch (YamlException ex)
        {
            problems.Add($"{file} is not valid YAML: {ex.Message}");
            return null;
        }
    }

    private static JsonNode? ReadJson(string root, string file, List<string> problems)
    {
        var path = Path.Combine(root, file);
        if (!File.Exists(path))
        {
            problems.Add($"{file} does not exist.");
            return null;
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch (JsonException ex)
        {
            problems.Add($"{file} is not valid JSON: {ex.Message}");
            return null;
        }
    }

    private static JsonNode? Get(JsonNode? node, params string[] path)
    {
        foreach (var key in path)
        {
            node = node is JsonObject mapping && mapping.TryGetPropertyValue(key, out var value) ? value : null;
        }

        return node;
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static string Describe(IReadOnlyDictionary<string, int> capacities) =>
        capacities.Count == 0 ? "none" : string.Join(", ", capacities.Select(pair => $"{pair.Key} {pair.Value}"));

    // Repository-relative paths (with /) of the files that match each entry; an entry may end in a *.bicep pattern.
    private static IEnumerable<string> Expand(string root, IEnumerable<string> entries)
    {
        foreach (var entry in entries)
        {
            var folder = Path.GetDirectoryName(entry)!.Replace('\\', '/');
            var pattern = Path.GetFileName(entry);
            var directory = Path.Combine(root, folder);
            if (!Directory.Exists(directory))
            {
                continue;
            }

            // EnumerateFiles on Windows lets *.ps1 match *.ps1xml too, so the names are matched again exactly.
            foreach (var file in Directory.EnumerateFiles(directory, pattern)
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: false))
                .Order(StringComparer.Ordinal))
            {
                yield return $"{folder}/{file}";
            }
        }
    }

    private static IEnumerable<string> ScriptFiles(string root, string pattern) => Expand(root, [$"scripts/{pattern}", $"infra/hooks/{pattern}"]);

    [GeneratedRegex(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"\A([0-9][0-9]-.+|_common|preflight)\.(sh|ps1)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PairedScriptPattern();

    [GeneratedRegex(@"\A.+\.(sh|ps1)\z", RegexOptions.CultureInvariant)]
    private static partial Regex AnyScriptPattern();
}
