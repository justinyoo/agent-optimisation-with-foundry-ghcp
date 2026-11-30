using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ContosoTravel.Agent.Tools.Optimization;

/// <summary>A learned skill of an optimization candidate.</summary>
/// <param name="Name">The skill name.</param>
/// <param name="Description">The one-line description the skill catalog lists.</param>
/// <param name="Body">The skill text.</param>
public sealed record OptimizationSkill(string Name, string Description, string Body = "");

/// <summary>
/// The configuration one immutable agent version runs with: model, instructions, and what an optimizer changed.
/// </summary>
/// <remarks>
/// Port of <c>OptimizationConfig</c> in the Python package <c>azure-ai-agentserver-optimization</c>.
/// <see cref="AgentConfigurationLoader"/> finds the active configuration.
/// </remarks>
public sealed class AgentConfiguration
{
    /// <summary>The instructions, or null when the configuration has none.</summary>
    public string? Instructions { get; init; }

    /// <summary>The model deployment, or null when the configuration leaves it to the environment.</summary>
    public string? Model { get; init; }

    /// <summary>The sampling temperature. The Python agent did not pass it to the model, and neither does this one.</summary>
    public double? Temperature { get; init; }

    /// <summary>
    /// The skills that <see cref="ComposeInstructions"/> lists. Only inline and resolver configurations carry them;
    /// a local folder only reports its <see cref="SkillsDirectory"/>, as in Python.
    /// </summary>
    public IReadOnlyList<OptimizationSkill> Skills { get; init; } = [];

    /// <summary>The full path of a local configuration's skill folder when it exists.</summary>
    public string? SkillsDirectory { get; init; }

    /// <summary>Optimized tool definitions in the OpenAI function-calling list format.</summary>
    public IReadOnlyList<JsonElement> ToolDefinitions { get; init; } = [];

    /// <summary>
    /// Where the configuration came from: <c>env:OPTIMIZATION_CONFIG</c>, <c>api:candidate:&lt;id&gt;</c>, or
    /// <c>local:&lt;candidate folder&gt;</c>. The agent logs it as <c>config_source</c>.
    /// </summary>
    public string Source { get; init; } = "defaults";

    /// <summary>The requested candidate ID. A local configuration keeps it when it falls back to <c>baseline</c>.</summary>
    public string? CandidateId { get; init; }

    /// <summary>
    /// The SHA-256 of <see cref="ComposeInstructions"/>. The agent logs its first 12 characters as
    /// <c>instruction_sha</c>, and a deployment records it as <c>CONTOSO_INSTRUCTION_SHA</c>.
    /// </summary>
    public string InstructionSha => Sha256(ComposeInstructions());

    /// <summary>
    /// The instructions with the skill catalog appended, like Python <c>compose_instructions()</c>; the instructions
    /// alone when there are no skills.
    /// </summary>
    public string ComposeInstructions()
    {
        var instructions = Instructions ?? string.Empty;
        if (Skills.Count == 0)
        {
            return instructions;
        }

        List<string> lines = instructions.Length > 0 ? [instructions, string.Empty, "## Available Skills"] : ["## Available Skills"];
        lines.AddRange(Skills.Select(skill => $"- **{skill.Name}**: {skill.Description}"));
        return string.Join('\n', lines);
    }

    /// <summary>
    /// The lowercase hex SHA-256 of <paramref name="text"/> as UTF-8, like Python
    /// <c>hashlib.sha256(text.encode("utf-8")).hexdigest()</c>. Line endings are hashed as they are; text read by
    /// <see cref="AgentConfigurationLoader"/> already has LF endings.
    /// </summary>
    public static string Sha256(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
