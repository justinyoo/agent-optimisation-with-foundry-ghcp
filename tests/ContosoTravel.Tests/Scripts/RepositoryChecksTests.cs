using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class RepositoryChecksTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("contoso-repository-checks-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void VersionRequirement_ReadsAzureYamlRules_WithPrereleasesBeforeTheirRelease()
    {
        static SemanticVersion Version(string text) => SemanticVersion.TryParse(text)!;

        Assert.Equal(Version("7.7.0"), SemanticVersion.TryParse("PowerShell 7.7.0"));
        Assert.True(VersionRequirement.IsMetBy(">= 0.0.17-preview", Version("0.0.17-preview")));
        Assert.True(VersionRequirement.IsMetBy(">= 0.0.17-preview", Version("0.0.17")));
        Assert.False(VersionRequirement.IsMetBy(">= 0.0.17-preview", Version("0.0.16")));
        Assert.False(VersionRequirement.IsMetBy(">= 11.0.100", Version("11.0.100-rc.2.25502.107")));
        Assert.True(VersionRequirement.IsMetBy(">= 1.2.0-beta.10", Version("1.2.0-beta.11")));
        Assert.False(VersionRequirement.IsMetBy(">= 1.2.0-beta.10", Version("1.2.0-beta.9")));
        Assert.False(VersionRequirement.IsMetBy(">=1.0.0, <2.0.0", Version("2.0.0")));
        Assert.True(VersionRequirement.IsMetBy("< 1.0.0 || >= 2.0.0", Version("2.0.0")));
        Assert.Null(VersionRequirement.IsMetBy("~1.2", Version("1.2.0")));
    }

    [Fact]
    public void Configuration_PassesForTheRepository_AndNamesEachBrokenSetting()
    {
        Assert.Empty(RepositoryChecks.Configuration(RepositoryPaths.FindRoot()));

        var manifest = CopyConfiguration()
            .Replace("context: ../../..\n            remoteBuild: true", "context: ../../..\n            remoteBuild: false", StringComparison.Ordinal)
            .Replace(
                "\nhooks:\n",
                "\nhooks:\n    predeploy:\n        posix:\n            shell: sh\n            run: ./infra/hooks/predeploy.sh\n        windows:\n            shell: bash\n            run: ./infra/hooks/predeploy.ps1\n",
                StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(root, "azure.yaml"), manifest.TrimEnd('\n') + "\nworkflows:\n    up: []\n");
        File.Delete(Path.Combine(root, "infra", "hooks", "postup.ps1"));
        File.WriteAllText(Path.Combine(root, "data", "fine-tuning-review.json"), "{\"name\": }");

        var problems = RepositoryChecks.Configuration(root);

        Assert.Equal(6, problems.Count);
        Assert.Contains(problems, problem => problem.StartsWith("azure.yaml: remove workflows", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.StartsWith("azure.yaml: services.web.docker should be {\"path\":\"Dockerfile\",\"context\":\"../../..\",\"remoteBuild\":true}", StringComparison.Ordinal));
        Assert.Contains("azure.yaml: hooks.postup.windows runs infra/hooks/postup.ps1, which does not exist.", problems);
        Assert.Contains("azure.yaml: hooks.predeploy.posix runs infra/hooks/predeploy.sh, which does not exist.", problems);
        Assert.Contains("azure.yaml: hooks.predeploy.windows should run a .ps1 script with shell pwsh; found shell bash, run ./infra/hooks/predeploy.ps1.", problems);
        Assert.Contains(problems, problem => problem.StartsWith("data/fine-tuning-review.json is not valid JSON", StringComparison.Ordinal));
    }

    [Fact]
    public void Configuration_AcceptsLocalImageBuilds_WhenBothServicesUseThem()
    {
        var manifest = CopyConfiguration().Replace("remoteBuild: true", "remoteBuild: false", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(root, "azure.yaml"), manifest);

        Assert.Empty(RepositoryChecks.Configuration(root));
    }

    [Theory]
    [InlineData("'2'", true)]
    [InlineData("'12'", true)]
    [InlineData("'v2'", false)]
    [InlineData("2", false)]
    [InlineData("'0'", false)]
    [InlineData("'01'", false)]
    public void Configuration_AcceptsAnyQuotedScorecardVersionNumber(string version, bool accepted)
    {
        var repository = RepositoryPaths.FindRoot();
        foreach (var file in RepositoryChecks.JsonFiles.Concat(["azure.yaml", "infra/main.parameters.json", "src/agent/eval.yaml"]))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
            File.Copy(Path.Combine(repository, file), Path.Combine(root, file));
        }

        Directory.CreateDirectory(Path.Combine(root, "infra", "hooks"));
        foreach (var hook in Directory.GetFiles(Path.Combine(repository, "infra", "hooks")))
        {
            File.Copy(hook, Path.Combine(root, "infra", "hooks", Path.GetFileName(hook)));
        }

        var evaluation = Path.Combine(root, "src", "agent", "eval.yaml");
        var text = File.ReadAllText(evaluation);
        Assert.Contains("version: '1'", text, StringComparison.Ordinal);
        File.WriteAllText(evaluation, text.Replace("version: '1'", $"version: {version}", StringComparison.Ordinal));

        var problems = RepositoryChecks.Configuration(root);

        if (accepted)
        {
            Assert.Empty(problems);
        }
        else
        {
            var problem = Assert.Single(problems);
            Assert.StartsWith("src/agent/eval.yaml: evaluators should be one scorecard", problem, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LayoutChecks_FlagExtraInfraEntries_RoleGuids_MissingTwins_RequiresLines_AndExecutableBits()
    {
        foreach (var entry in RepositoryChecks.InfraEntries)
        {
            if (entry.EndsWith('/'))
            {
                Directory.CreateDirectory(Path.Combine(root, "infra", entry));
            }
            else
            {
                Write($"infra/{entry}", "");
            }
        }

        Write("infra/main.json", "{}");
        Write("infra/.DS_Store", "");
        Write("infra/modules/web-roles.bicep", "var ok = roleDefinitions('Foundry User').id\nvar role = 'b24988ac-6180-42a0-ab88-20f7382dd24c'\n");
        Write("infra/modules/acr.bicep", "var eject = '7f951dda-4ed3-4680-a7ca-43fe172d538d'\n");
        Write("infra/hooks/postup.sh", "");
        Write("infra/hooks/postup.ps1", "#Requires -Version 7.6\n");
        Write("scripts/04-run.sh", "");
        Write("scripts/04-run.ps1", "Set-StrictMode -Version Latest\n");
        Write("scripts/05-next.sh", "");
        Write("scripts/helper.sh", "");

        Assert.Equal(
            ["infra/ holds only README.md, abbreviations.json, hooks/, main.bicep, main.parameters.json, modules/, resources.bicep; move or delete infra/main.json (Bicep modules go in infra/modules/, azd hooks in infra/hooks/, session scripts in scripts/)."],
            RepositoryChecks.InfraRoot(root));
        Assert.Equal(["infra/modules/web-roles.bicep:2 holds a GUID literal; resolve roles by name with roleDefinitions('<role name>').id."], RepositoryChecks.RoleGuidLiterals(root));
        Assert.Equal(["scripts/05-next.sh has no twin scripts/05-next.ps1; every step needs a bash and a PowerShell script."], RepositoryChecks.ShellPairs(root));
        Assert.Equal(["scripts/04-run.ps1: line 1 must be #Requires -Version 7.6; found 'Set-StrictMode -Version Latest'."], RepositoryChecks.PowerShellRequires(root));
        Assert.Equal(
            ["infra/hooks/postup.sh is not executable in git; run: git update-index --chmod=+x infra/hooks/postup.sh"],
            RepositoryChecks.ExecutableScripts("100755 a1 0\tscripts/04-run.sh\0100644 b2 0\tscripts/_common.sh\0100644 c3 0\tinfra/hooks/postup.sh\0100644 d4 0\tscripts/README.md\0"));
    }

    [Fact]
    public void ShellPortability_FlagsBash4AndRemovedTools_ButNotComments()
    {
        string[] lines =
        [
            "declare -A seen=()",
            "mapfile -t rows < rows.txt",
            "lower=\"${name,,}\"",
            "# jq and python3 in a comment are fine",
            "value=\"$(jq -r .id file.json)\"",
            ".venv/bin/python src/app.py",
            "printf '%s' \"$name\" | tr '[:upper:]' '[:lower:]'",
            "first=\"$(sed -n 1p file)\"",
            "sed -i 's/a/b/' file",
            "contoso_app foundry-ready --timeout 600",
        ];

        Assert.Equal(
            [
                "x.sh:1 uses an associative array, which needs bash 4.",
                "x.sh:2 uses mapfile or readarray, which need bash 4; use a while read loop.",
                "x.sh:3 uses case conversion, which needs bash 4; use tr.",
                "x.sh:5 uses jq, Python, sha256sum, or realpath, which the toolchain does not include; read values with az --query or a src/scripts app.",
                "x.sh:6 uses jq, Python, sha256sum, or realpath, which the toolchain does not include; read values with az --query or a src/scripts app.",
                "x.sh:9 uses sed -i, which GNU and BSD sed read differently.",
            ],
            RepositoryChecks.ShellPortability("x.sh", lines));
    }

    [Fact]
    public void Names_AllowListedFolders_AndPendingFiles_FlagOnlyTheRest()
    {
        var rule = new NameRule("the old name", "old-name", IgnoreCase: true, ["README.md", "archive/"], new HashSet<string> { "docs/later.md", "docs/clean.md" });
        var matches = RepositoryChecks.ParseGrep(
            "README.md\u00001\u0000Session OLD-NAME\n"
            + "archive/example.md\u00002\u0000old-name\n"
            + "docs/later.md\u00003\u0000old-name\n"
            + "src/README.md\u00004\u0000  old-name here\r\n");

        var result = RepositoryChecks.Names(rule, matches);

        Assert.Equal(4, matches.Count);
        Assert.Equal(["src/README.md:4 mentions the old name: old-name here"], result.Problems);
        Assert.Equal(["docs/later.md"], result.PendingFiles);
        Assert.Equal(["docs/clean.md"], result.ResolvedFiles);
    }

    private void Write(string path, string text)
    {
        var full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    // Copies the files the configuration check reads into root and returns azure.yaml with LF line endings.
    private string CopyConfiguration()
    {
        var repository = RepositoryPaths.FindRoot();
        foreach (var file in RepositoryChecks.JsonFiles.Concat(["azure.yaml", "infra/main.parameters.json", "src/agent/eval.yaml"]))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, file))!);
            File.Copy(Path.Combine(repository, file), Path.Combine(root, file));
        }

        Directory.CreateDirectory(Path.Combine(root, "infra", "hooks"));
        foreach (var hook in Directory.GetFiles(Path.Combine(repository, "infra", "hooks")))
        {
            File.Copy(hook, Path.Combine(root, "infra", "hooks", Path.GetFileName(hook)));
        }

        return File.ReadAllText(Path.Combine(root, "azure.yaml")).ReplaceLineEndings("\n");
    }
}
