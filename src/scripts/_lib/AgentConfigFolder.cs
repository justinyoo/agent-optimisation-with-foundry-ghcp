// Agent configuration folders for the file-based apps in src/scripts: `#:include _lib/AgentConfigFolder.cs` next to
// _lib/PyYaml.cs, with the ContosoTravel.Agent.Tools `#:project` directive and the YamlDotNet `#:package` directive.
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools.Optimization;
using YamlDotNet.Core;

namespace ContosoTravel.Scripts;

/// <summary>What one <c>src/agent/.agent_configs/&lt;name&gt;</c> folder deploys.</summary>
/// <param name="Name">The folder name: the <c>CONTOSO_CONFIGURATION</c> value that selects it.</param>
/// <param name="Folder">The folder's full path.</param>
/// <param name="Exists">False when the folder does not exist; the other values are then null.</param>
/// <param name="Model">The <c>model</c> of <c>metadata.yaml</c>, or null.</param>
/// <param name="InstructionName">The <c>instruction_file</c> of <c>metadata.yaml</c> (default <c>instructions.md</c>), relative to the folder.</param>
/// <param name="InstructionFile">The instruction file's full path.</param>
/// <param name="InstructionSha">
/// The SHA-256 the agent logs as <c>instruction_sha</c> and deployments record as <c>CONTOSO_INSTRUCTION_SHA</c>: of the
/// composed instructions with LF line endings, so it is the same on Windows and Linux checkouts.
/// </param>
public sealed record AgentConfigInfo(
    string Name,
    string Folder,
    bool Exists,
    string? Model,
    string? InstructionName,
    string? InstructionFile,
    string? InstructionSha);

/// <summary>Reads agent configuration folders the way the hosted agent loads them.</summary>
public static class AgentConfigFolder
{
    /// <summary>The configurations folder of a repository: <c>src/agent/.agent_configs</c>.</summary>
    public static string Root(string repositoryRoot) => Path.Combine(repositoryRoot, "src", "agent", ".agent_configs");

    /// <summary>Describes the folder <paramref name="name"/> under <paramref name="configsRoot"/>.</summary>
    /// <exception cref="ScriptException">The name is not a plain folder name (exit code 2), its <c>metadata.yaml</c> is invalid, or it has no instructions (exit code 6).</exception>
    public static AgentConfigInfo Describe(string configsRoot, string name)
    {
        var folder = FolderOf(configsRoot, name);
        if (!Directory.Exists(folder))
        {
            return new AgentConfigInfo(name, folder, Exists: false, Model: null, InstructionName: null, InstructionFile: null, InstructionSha: null);
        }

        var metadata = Metadata(folder);
        var instructionName = InstructionName(metadata);
        string sha;
        try
        {
            sha = AgentConfigurationLoader.ComputeInstructionSha(Path.GetFullPath(configsRoot), name);
        }
        catch (InvalidOperationException ex)
        {
            throw new ScriptException($"{ex.Message} ({Path.Combine(folder, instructionName)})", exitCode: 6);
        }

        return new AgentConfigInfo(name, folder, Exists: true, Text(metadata["model"]), instructionName, Path.GetFullPath(Path.Combine(folder, instructionName)), sha);
    }

    /// <summary>The full path of the folder <paramref name="name"/>, which must be a plain folder name.</summary>
    /// <exception cref="ScriptException">The name is empty or a path (exit code 2).</exception>
    public static string FolderOf(string configsRoot, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ScriptException($"'{name}' is not a configuration folder name under .agent_configs.", exitCode: 2);
        }

        return Path.GetFullPath(Path.Combine(configsRoot, name));
    }

    /// <summary>The mapping in <c>metadata.yaml</c> (empty when the file is missing), read like <c>yaml.safe_load</c>.</summary>
    /// <exception cref="ScriptException">The file is not a YAML mapping.</exception>
    public static JsonObject Metadata(string folder)
    {
        var path = Path.Combine(folder, "metadata.yaml");
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            return PyYaml.Load(AgentConfigurationLoader.ReadText(path)) switch
            {
                null => [],
                JsonObject mapping => mapping,
                _ => throw new ScriptException($"{path} is not a YAML mapping."),
            };
        }
        catch (YamlException ex)
        {
            throw new ScriptException($"{path} is not valid YAML: {ex.Message}");
        }
    }

    /// <summary>The <c>instruction_file</c> of a <c>metadata.yaml</c> mapping, or <c>instructions.md</c> when it has none.</summary>
    public static string InstructionName(JsonObject metadata) => Text(metadata["instruction_file"]) ?? "instructions.md";

    // str(value) for the scalars metadata.yaml holds; null when the key is missing or null.
    private static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        _ => node.ToJsonString(),
    };
}
