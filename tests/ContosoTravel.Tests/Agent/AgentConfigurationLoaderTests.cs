using ContosoTravel.Agent.Tools;
using ContosoTravel.Agent.Tools.Optimization;
using Xunit;
using static ContosoTravel.Agent.Tools.Optimization.AgentConfigurationLoader;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

public sealed class AgentConfigurationLoaderTests : IDisposable
{
    // The full instruction_sha the Python agent logs for the baseline, whose instructions.md has LF endings in git:
    // hashlib.sha256(Path("src/agent/.agent_configs/baseline/instructions.md").read_text("utf-8").strip().encode()).hexdigest()
    // Update it together with the baseline instructions.
    private const string BaselineInstructionSha = "cf790fc55e6c01cfc45813baf9ded5c0148961d5ef110e13e589c4e9ffe21c64";

    private static readonly string RepositoryConfigs = Path.Combine(RepositoryRoot, "src", "agent", DefaultLocalDirectory);

    private readonly string _folder = Directory.CreateTempSubdirectory("contoso-configs-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Parent_instruction_file_reuses_the_baseline_instructions()
    {
        var baseline = LoadLocal(RepositoryConfigs, BaselineCandidate)!;
        var router = LoadLocal(RepositoryConfigs, "model-router")!;

        Assert.Equal("gpt-5.4", baseline.Model);
        Assert.Equal("model-router", router.Model);
        Assert.Equal($"local:{Path.Combine(RepositoryConfigs, "model-router")}", router.Source);
        Assert.Equal(baseline.Instructions, router.Instructions);
        Assert.Equal(BaselineInstructionSha, ComputeInstructionSha(RepositoryConfigs, "model-router"));
    }

    [Fact]
    public void Crlf_and_lf_checkouts_hash_like_the_python_agent()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryConfigs, BaselineCandidate, "instructions.md"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
        var lf = WriteCandidate(Path.Combine(_folder, "lf"), BaselineCandidate, null, text + "\n");
        var crlf = WriteCandidate(Path.Combine(_folder, "crlf"), BaselineCandidate, null, text.Replace("\n", "\r\n", StringComparison.Ordinal));

        Assert.Equal(BaselineInstructionSha, ComputeInstructionSha(lf));
        Assert.Equal(BaselineInstructionSha, ComputeInstructionSha(crlf));
        Assert.DoesNotContain('\r', LoadLocal(crlf)!.Instructions!);
    }

    [Fact]
    public async Task Inline_configuration_wins_and_lists_its_skills()
    {
        var variables = Variables(
            (ConfigVariable, """
                {
                  "instructions": "Plan compliant trips.",
                  "model": "gpt-5.4-mini",
                  "temperature": 0.2,
                  "skills": [
                    {"name": "budget-checker", "description": "Checks nightly caps.", "body": "Compare each rate."},
                    {"description": "A skill without a name is skipped."}
                  ],
                  "tools": [{"type": "function", "function": {"name": "search_hotels", "description": "Find hotels."}}]
                }
                """),
            (CandidateVariable, "model-router"),
            (LocalDirectoryVariable, RepositoryConfigs));

        var configuration = (await LoadAsync(variables, cancellationToken: TestContext.Current.CancellationToken))!;

        Assert.Equal("env:OPTIMIZATION_CONFIG", configuration.Source);
        Assert.Equal("gpt-5.4-mini", configuration.Model);
        Assert.Equal(0.2, configuration.Temperature);
        Assert.Equal([new OptimizationSkill("budget-checker", "Checks nightly caps.", "Compare each rate.")], configuration.Skills);
        Assert.Single(configuration.ToolDefinitions);
        Assert.Equal("Plan compliant trips.\n\n## Available Skills\n- **budget-checker**: Checks nightly caps.", configuration.ComposeInstructions());
        Assert.Equal(
            "## Available Skills\n- **budget-checker**: Checks nightly caps.",
            new AgentConfiguration { Skills = configuration.Skills }.ComposeInstructions());
    }

    [Fact]
    public async Task Candidate_folder_is_selected_and_falls_back_to_the_baseline()
    {
        WriteCandidate(_folder, BaselineCandidate, "name: contoso-travel\nmodel: gpt-5.4\n", "Baseline instructions.");
        WriteCandidate(_folder, "cand_opt_mini", "model: gpt-5.4-mini\ninstruction_file: ../baseline/instructions.md\n", null);

        var selected = await Load("cand_opt_mini");
        var missing = await Load("cand_opt_missing");
        var unset = await Load(null);

        Assert.Equal(("gpt-5.4-mini", $"local:{Path.Combine(_folder, "cand_opt_mini")}", "cand_opt_mini"), (selected.Model, selected.Source, selected.CandidateId));
        Assert.Equal("Baseline instructions.", selected.Instructions);
        Assert.Equal(("gpt-5.4", $"local:{Path.Combine(_folder, BaselineCandidate)}", "cand_opt_missing"), (missing.Model, missing.Source, missing.CandidateId));
        Assert.Equal(("gpt-5.4", $"local:{Path.Combine(_folder, BaselineCandidate)}", null), (unset.Model, unset.Source, unset.CandidateId));

        async Task<AgentConfiguration> Load(string? candidateId) =>
            (await LoadAsync(Variables((CandidateVariable, candidateId), (LocalDirectoryVariable, _folder)), cancellationToken: TestContext.Current.CancellationToken))!;
    }

    [Theory]
    [InlineData(false, "model: gpt-5.4", "Plan trips.", "Set FOUNDRY_PROJECT_ENDPOINT or AZURE_AI_PROJECT_ENDPOINT.")]
    [InlineData(true, null, null, "No optimization configuration found. Expected .agent_configs/baseline/metadata.yaml or an applied candidate.")]
    [InlineData(true, "model: gpt-5.4", " \n ", "The active optimization configuration has no instructions.")]
    [InlineData(true, "name: contoso-travel", "Plan trips.", "The active config must specify a model deployment.")]
    public async Task Startup_errors_match_the_python_agent(bool endpoint, string? metadata, string? instructions, string message)
    {
        if (metadata is not null)
        {
            WriteCandidate(_folder, BaselineCandidate, metadata, instructions);
        }

        var variables = Variables(
            ("FOUNDRY_PROJECT_ENDPOINT", endpoint ? "https://contoso.example/api/projects/travel" : null),
            (LocalDirectoryVariable, _folder));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => AgentSettings.LoadAsync(variables, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task Settings_fall_back_to_the_environment_like_the_python_agent()
    {
        WriteCandidate(_folder, BaselineCandidate, "name: contoso-travel\n", "Plan trips.");

        var settings = await AgentSettings.LoadAsync(
            Variables(
                ("FOUNDRY_PROJECT_ENDPOINT", ""),
                ("AZURE_AI_PROJECT_ENDPOINT", "https://contoso.example/api/projects/travel"),
                ("AZURE_AI_MODEL_DEPLOYMENT_NAME", "gpt-5.4-mini"),
                (LocalDirectoryVariable, _folder)),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            ("https://contoso.example/api/projects/travel", "gpt-5.4-mini", "Plan trips.", "local", Toolset.Original),
            (settings.ProjectEndpoint, settings.Model, settings.Instructions, settings.Version, settings.Toolset));
    }

    [Theory]
    [InlineData("2", Toolset.Fixed)]
    [InlineData(" 1 ", Toolset.Original)]
    [InlineData("", Toolset.Original)]
    public async Task Toolset_comes_from_the_deployed_version(string value, Toolset expected)
    {
        WriteCandidate(_folder, BaselineCandidate, "model: gpt-5.4\n", "Plan trips.");

        var settings = await AgentSettings.LoadAsync(
            Variables(
                ("FOUNDRY_PROJECT_ENDPOINT", "https://contoso.example/api/projects/travel"),
                ("CONTOSO_TOOLSET", value),
                (LocalDirectoryVariable, _folder)),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(expected, settings.Toolset);
    }

    [Fact]
    public async Task Unknown_toolset_stops_the_agent()
    {
        WriteCandidate(_folder, BaselineCandidate, "model: gpt-5.4\n", "Plan trips.");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => AgentSettings.LoadAsync(
            Variables(
                ("FOUNDRY_PROJECT_ENDPOINT", "https://contoso.example/api/projects/travel"),
                ("CONTOSO_TOOLSET", "3"),
                (LocalDirectoryVariable, _folder)),
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal("CONTOSO_TOOLSET must be 1 or 2; got '3'.", error.Message);
    }

    [Fact]
    public void Relative_local_directory_is_found_above_the_app_folder_or_the_working_directory()
    {
        var configs = Directory.CreateDirectory(Path.Combine(_folder, "src", "agent", DefaultLocalDirectory)).FullName;
        var app = Directory.CreateDirectory(Path.Combine(_folder, "src", "agent", "ContosoTravel.Agent", "bin", "Debug", "net11.0")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_folder, "elsewhere")).FullName;

        Assert.Equal(configs, ResolveLocalDirectory(null, app, elsewhere));
        Assert.Equal(configs, ResolveLocalDirectory(DefaultLocalDirectory, elsewhere, app));
        Assert.Equal(elsewhere, ResolveLocalDirectory(elsewhere, app, app));
    }

    private static Func<string, string?> Variables(params (string Name, string? Value)[] values)
    {
        var variables = values.ToDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);
        return name => variables.GetValueOrDefault(name);
    }

    private static string WriteCandidate(string localDirectory, string candidateId, string? metadata, string? instructions)
    {
        var folder = Directory.CreateDirectory(Path.Combine(localDirectory, candidateId)).FullName;
        if (metadata is not null)
        {
            File.WriteAllText(Path.Combine(folder, "metadata.yaml"), metadata);
        }

        if (instructions is not null)
        {
            File.WriteAllText(Path.Combine(folder, "instructions.md"), instructions);
        }

        return localDirectory;
    }
}
