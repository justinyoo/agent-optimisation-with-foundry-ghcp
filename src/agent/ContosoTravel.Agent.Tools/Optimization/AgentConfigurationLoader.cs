using System.Globalization;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Identity;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace ContosoTravel.Agent.Tools.Optimization;

/// <summary>
/// Finds the active <see cref="AgentConfiguration"/> the way Python <c>azure.ai.agentserver.optimization.load_config()</c>
/// does.
/// </summary>
/// <remarks>
/// <para>
/// The first source that matches wins: the inline JSON in <c>OPTIMIZATION_CONFIG</c>; the resolver API when both
/// <c>OPTIMIZATION_CANDIDATE_ID</c> and <c>OPTIMIZATION_RESOLVE_ENDPOINT</c> are set; then the folder
/// <c>OPTIMIZATION_LOCAL_DIR/&lt;candidate&gt;</c>, or <c>OPTIMIZATION_LOCAL_DIR/baseline</c> when no candidate is set or
/// its folder does not exist. The .NET package <c>Azure.AI.AgentServer.Optimization</c> 1.0.0-beta.1 documents an
/// <c>OptimizationOptionsLoader</c> but does not ship one and cannot read a local folder, so this class replaces it.
/// </para>
/// <para>
/// A candidate folder holds <c>metadata.yaml</c> (<c>model</c>, <c>temperature</c>, <c>instruction_file</c>,
/// <c>skill_dir</c>, <c>tool_file</c>; other keys are ignored), <c>instructions.md</c>, <c>tools.json</c>, and
/// <c>skills/</c>. Its file paths are relative to the candidate folder and may leave it, so
/// <c>instruction_file: ../baseline/instructions.md</c> reuses the baseline instructions. Files are read like Python
/// <c>Path.read_text(encoding="utf-8")</c>: CRLF and CR become LF, so a Windows checkout and a Linux checkout give the
/// same instructions and the same <see cref="AgentConfiguration.InstructionSha"/>.
/// </para>
/// </remarks>
public static class AgentConfigurationLoader
{
    /// <summary>Inline JSON configuration; it wins over every other source.</summary>
    public const string ConfigVariable = "OPTIMIZATION_CONFIG";

    /// <summary>The candidate to load: a folder under the local directory, or a candidate of the resolver API.</summary>
    public const string CandidateVariable = "OPTIMIZATION_CANDIDATE_ID";

    /// <summary>The local configuration directory; <see cref="DefaultLocalDirectory"/> when unset.</summary>
    public const string LocalDirectoryVariable = "OPTIMIZATION_LOCAL_DIR";

    /// <summary>The job-scoped resolver endpoint an optimization job sets for its temporary agent versions.</summary>
    public const string ResolveEndpointVariable = "OPTIMIZATION_RESOLVE_ENDPOINT";

    /// <summary>The local configuration directory when <see cref="LocalDirectoryVariable"/> is unset.</summary>
    public const string DefaultLocalDirectory = ".agent_configs";

    /// <summary>The candidate folder used when no other candidate is selected.</summary>
    public const string BaselineCandidate = "baseline";

    internal const string NotFoundMessage =
        "No optimization configuration found. Expected .agent_configs/baseline/metadata.yaml or an applied candidate.";

    internal const string NoInstructionsMessage = "The active optimization configuration has no instructions.";

    private const string ResolverApiVersion = "2025-11-15-preview";
    private const string ResolverScope = "https://ai.azure.com/.default";

    private static readonly string[] MetadataKeys = ["model", "temperature", "instruction_file", "skill_dir", "tool_file"];
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly IDeserializer Yaml = new DeserializerBuilder().Build();

    /// <summary>Loads the active configuration from the process environment, or returns null when there is none.</summary>
    /// <param name="credential">The resolver API credential; <c>DefaultAzureCredential</c> when null, as in Python.</param>
    /// <param name="cancellationToken">Cancels the resolver API call.</param>
    public static Task<AgentConfiguration?> LoadAsync(TokenCredential? credential = null, CancellationToken cancellationToken = default) =>
        LoadAsync(Environment.GetEnvironmentVariable, credential, cancellationToken);

    /// <summary>Loads the active configuration from <paramref name="environment"/>, or returns null when there is none.</summary>
    /// <param name="environment">Looks up an environment variable; returns null when it is not set.</param>
    /// <param name="credential">The resolver API credential; <c>DefaultAzureCredential</c> when null, as in Python.</param>
    /// <param name="cancellationToken">Cancels the resolver API call.</param>
    /// <exception cref="InvalidDataException"><c>OPTIMIZATION_CONFIG</c> or a <c>metadata.yaml</c> is invalid.</exception>
    /// <exception cref="InvalidOperationException">The resolver API did not return the candidate.</exception>
    public static async Task<AgentConfiguration?> LoadAsync(
        Func<string, string?> environment,
        TokenCredential? credential = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (Setting(environment, ConfigVariable) is { } inline)
        {
            return ParseInline(inline);
        }

        var candidateId = Setting(environment, CandidateVariable);
        var endpoint = Setting(environment, ResolveEndpointVariable)?.TrimEnd('/');
        if (candidateId is not null && !string.IsNullOrEmpty(endpoint))
        {
            return await ResolveCandidateAsync(endpoint, candidateId, credential ?? new DefaultAzureCredential(), cancellationToken)
                .ConfigureAwait(false);
        }

        return LoadLocal(ResolveLocalDirectory(Setting(environment, LocalDirectoryVariable)), candidateId);
    }

    /// <summary>
    /// Loads the folder <paramref name="candidateId"/> under <paramref name="localDirectory"/>, or the <c>baseline</c>
    /// folder when no candidate is given or its folder does not exist. Returns null when neither folder exists.
    /// </summary>
    /// <exception cref="InvalidDataException">The candidate's <c>metadata.yaml</c> is invalid.</exception>
    public static AgentConfiguration? LoadLocal(string localDirectory, string? candidateId = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(localDirectory);
        if (!Directory.Exists(localDirectory))
        {
            return null;
        }

        candidateId = string.IsNullOrEmpty(candidateId) ? null : candidateId;
        var candidatePath = candidateId is not null && Directory.Exists(Path.Combine(localDirectory, candidateId))
            ? Path.Combine(localDirectory, candidateId)
            : Path.Combine(localDirectory, BaselineCandidate);
        if (!Directory.Exists(candidatePath))
        {
            return null;
        }

        var metadata = ReadMetadata(Path.Combine(candidatePath, "metadata.yaml"));
        var instructionPath = Path.Combine(candidatePath, metadata.GetValueOrDefault("instruction_file", "instructions.md"));
        var skillsPath = Path.GetFullPath(Path.Combine(candidatePath, metadata.GetValueOrDefault("skill_dir", "skills")));
        return new AgentConfiguration
        {
            Instructions = File.Exists(instructionPath) ? PyText.Strip(ReadText(instructionPath)) : null,
            Model = metadata.GetValueOrDefault("model"),
            Temperature = double.TryParse(metadata.GetValueOrDefault("temperature"), NumberStyles.Float, CultureInfo.InvariantCulture, out var temperature)
                ? temperature
                : null,
            SkillsDirectory = Directory.Exists(skillsPath) ? skillsPath : null,
            ToolDefinitions = ReadToolDefinitions(Path.Combine(candidatePath, metadata.GetValueOrDefault("tool_file", "tools.json"))),
            Source = $"local:{candidatePath}",
            CandidateId = candidateId,
        };
    }

    /// <summary>
    /// The instruction SHA the agent logs for a local configuration, and so the value to record as
    /// <c>CONTOSO_INSTRUCTION_SHA</c> when deploying it. Unlike <c>sha256sum</c> of the instruction file, it is the same on
    /// Windows and Linux checkouts and follows <c>instruction_file</c> to the instructions the candidate really uses.
    /// </summary>
    /// <param name="localDirectory">The local configuration directory, for example <c>src/agent/.agent_configs</c>.</param>
    /// <param name="candidateId">The candidate folder (the <c>CONTOSO_CONFIGURATION</c> value), or null for the baseline.</param>
    /// <exception cref="InvalidOperationException">There is no configuration, or it has no instructions; the agent would not start.</exception>
    public static string ComputeInstructionSha(string localDirectory, string? candidateId = null)
    {
        var configuration = LoadLocal(localDirectory, candidateId) ?? throw new InvalidOperationException(NotFoundMessage);
        return AgentConfiguration.Sha256(ComposeRequiredInstructions(configuration));
    }

    /// <summary>
    /// Resolves the local configuration directory from <paramref name="configuredDirectory"/>, or
    /// <see cref="DefaultLocalDirectory"/> when it is empty.
    /// </summary>
    /// <remarks>
    /// Python resolves a relative directory against the folder of <c>main.py</c>. Here it is the first existing match
    /// under the app folder (<c>/app</c> in the image) or one of its parents (<c>dotnet run</c> builds into
    /// <c>src/agent/ContosoTravel.Agent/bin</c>), then under the working directory or one of its parents. When nothing
    /// matches, the path under the app folder is returned.
    /// </remarks>
    public static string ResolveLocalDirectory(string? configuredDirectory = null) =>
        ResolveLocalDirectory(configuredDirectory, AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    /// <inheritdoc cref="ResolveLocalDirectory(string?)"/>
    /// <param name="configuredDirectory">The configured directory, absolute or relative.</param>
    /// <param name="baseDirectory">The app folder.</param>
    /// <param name="workingDirectory">The working directory.</param>
    public static string ResolveLocalDirectory(string? configuredDirectory, string baseDirectory, string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseDirectory);
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        var directory = string.IsNullOrEmpty(configuredDirectory) ? DefaultLocalDirectory : configuredDirectory;
        if (Path.IsPathFullyQualified(directory))
        {
            return directory;
        }

        var candidates = Ancestors(baseDirectory).Concat(Ancestors(workingDirectory))
            .Select(root => Path.GetFullPath(Path.Combine(root, directory)))
            .ToList();
        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];

        static IEnumerable<string> Ancestors(string start)
        {
            for (var current = new DirectoryInfo(start); current is not null; current = current.Parent)
            {
                yield return current.FullName;
            }
        }
    }

    /// <summary>
    /// Reads a UTF-8 text file like Python <c>Path.read_text(encoding="utf-8")</c>: CRLF and lone CR become LF, and a
    /// byte order mark is kept.
    /// </summary>
    /// <exception cref="DecoderFallbackException">The file is not valid UTF-8.</exception>
    public static string ReadText(string path) =>
        StrictUtf8.GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>The composed instructions, or the Python agent's error when they are empty.</summary>
    internal static string ComposeRequiredInstructions(AgentConfiguration configuration)
    {
        var instructions = configuration.ComposeInstructions();
        return PyText.Strip(instructions).Length > 0 ? instructions : throw new InvalidOperationException(NoInstructionsMessage);
    }

    // Python reads the variables with os.environ.get(name, "").strip(); an empty value counts as unset.
    private static string? Setting(Func<string, string?> environment, string name) =>
        environment(name) is { } value && PyText.Strip(value) is { Length: > 0 } stripped ? stripped : null;

    private static Dictionary<string, string> ReadMetadata(string path)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return metadata;
        }

        object? document;
        try
        {
            document = Yaml.Deserialize<object?>(ReadText(path));
        }
        catch (Exception exception) when (exception is YamlException or IOException or DecoderFallbackException)
        {
            throw new InvalidDataException($"Invalid metadata file {path}: {exception.Message}", exception);
        }

        if (document is null)
        {
            return metadata;
        }

        if (document is not IDictionary<object, object?> mapping)
        {
            throw new InvalidDataException($"Invalid metadata file {path}: expected a YAML mapping at the top level");
        }

        foreach (var (key, value) in mapping)
        {
            if (key is string name && MetadataKeys.Contains(name) && value is not null)
            {
                metadata[name] = value as string
                    ?? throw new InvalidDataException($"Invalid metadata file {path}: '{name}' must be a single value");
            }
        }

        return metadata;
    }

    // Like Python: a missing, unreadable, or non-list tools file means no tool definitions.
    private static IReadOnlyList<JsonElement> ReadToolDefinitions(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(ReadText(path));
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? [.. document.RootElement.EnumerateArray().Select(item => item.Clone())]
                : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or DecoderFallbackException)
        {
            return [];
        }
    }

    private static AgentConfiguration ParseInline(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return FromCandidateJson(document.RootElement, $"env:{ConfigVariable}", candidateId: null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"Bad {ConfigVariable} env var: {exception.Message}", exception);
        }
    }

    // The candidate payload of OPTIMIZATION_CONFIG and the resolver API:
    // {"instructions", "model", "temperature", "skills": [{"name", "description", "body"}], "tools": [...]}.
    private static AgentConfiguration FromCandidateJson(JsonElement root, string source, string? candidateId)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Expected a JSON object, got {root.ValueKind}");
        }

        List<OptimizationSkill> skills = [];
        if (root.TryGetProperty("skills", out var skillArray) && skillArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var skill in skillArray.EnumerateArray())
            {
                if (skill.ValueKind == JsonValueKind.Object && Text(skill, "name") is { Length: > 0 } name)
                {
                    skills.Add(new OptimizationSkill(name, Text(skill, "description") ?? string.Empty, Text(skill, "body") ?? string.Empty));
                }
            }
        }

        List<JsonElement> tools = [];
        if (root.TryGetProperty("tools", out var toolArray))
        {
            if (toolArray.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException($"Expected 'tools' to be a list, got {toolArray.ValueKind}");
            }

            tools.AddRange(toolArray.EnumerateArray().Select(item => item.Clone()));
        }

        return new AgentConfiguration
        {
            Instructions = Text(root, "instructions"),
            Model = Text(root, "model"),
            Temperature = root.TryGetProperty("temperature", out var temperature) && temperature.ValueKind == JsonValueKind.Number
                ? temperature.GetDouble()
                : null,
            Skills = skills,
            ToolDefinitions = tools,
            Source = source,
            CandidateId = candidateId,
        };

        static string? Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    /// <summary>
    /// Fetches <c>{endpoint}/candidates/{id}/config</c> with the Python resolver's scope, API version, and retries, and
    /// fails when it cannot. Unlike Python, it does not copy the candidate into the local folder or download its skill
    /// files: the agent only uses the configuration it returns.
    /// </summary>
    private static async Task<AgentConfiguration> ResolveCandidateAsync(
        string endpoint,
        string candidateId,
        TokenCredential credential,
        CancellationToken cancellationToken)
    {
        var pipeline = HttpPipelineBuilder.Build(new ResolverOptions(), new BearerTokenAuthenticationPolicy(credential, ResolverScope));
        using var message = pipeline.CreateMessage();
        message.Request.Method = RequestMethod.Get;
        message.Request.Uri.Reset(new Uri(
            $"{endpoint}/candidates/{Uri.EscapeDataString(candidateId)}/config?api-version={ResolverApiVersion}"));
        try
        {
            await pipeline.SendAsync(message, cancellationToken).ConfigureAwait(false);
            if (message.Response.IsError)
            {
                throw new RequestFailedException(message.Response);
            }

            using var document = JsonDocument.Parse(message.Response.Content.ToMemory());
            return FromCandidateJson(document.RootElement, $"api:candidate:{candidateId}", candidateId);
        }
        catch (Exception exception) when (exception is RequestFailedException or AuthenticationFailedException or JsonException or InvalidDataException)
        {
            throw new InvalidOperationException($"Failed to fetch config for candidate {candidateId}: {exception.Message}", exception);
        }
    }

    private sealed class ResolverOptions : ClientOptions;
}
