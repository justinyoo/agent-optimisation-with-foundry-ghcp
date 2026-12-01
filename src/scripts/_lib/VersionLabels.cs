// Version labels for the file-based apps in src/scripts: `#:include _lib/VersionLabels.cs` next to
// _common/ConsoleOutput.cs.
namespace ContosoTravel.Scripts;

/// <summary>
/// The session's version labels (v1, v2, ..., v4) and the azd environment values that record each one:
/// <c>CONTOSO_VERSION_&lt;KEY&gt;</c>, <c>CONTOSO_MODEL_&lt;KEY&gt;</c>, <c>CONTOSO_CONFIG_&lt;KEY&gt;</c>, and
/// <c>CONTOSO_TOOLSET_&lt;KEY&gt;</c>.
/// </summary>
public static class VersionLabels
{
    /// <summary>Every label, in the order the session builds them.</summary>
    public static IReadOnlyList<string> All { get; } =
        ["v1", "v2", "v2-quality", "v2-alt", "v3", "v3-router", "v3-student", "v3-tools", "v3-tools-student", "v4"];

    /// <summary>The environment-value key of <paramref name="label"/>: upper case with underscores (<c>v3-tools</c> is <c>V3_TOOLS</c>).</summary>
    /// <exception cref="ScriptException">The label is not one of <see cref="All"/> (exit code 2).</exception>
    public static string Key(string label) =>
        All.Contains(label, StringComparer.Ordinal)
            ? label.ToUpperInvariant().Replace('-', '_')
            : throw new ScriptException(
                $"Unknown label {label}. Use {string.Join(", ", All.Take(All.Count - 1))}, or {All[^1]}.",
                exitCode: 2);

    /// <summary>The azd value that holds the agent version of <paramref name="label"/>.</summary>
    public static string VersionVariable(string label) => "CONTOSO_VERSION_" + Key(label);

    /// <summary>The azd value that holds the model deployment of <paramref name="label"/>.</summary>
    public static string ModelVariable(string label) => "CONTOSO_MODEL_" + Key(label);

    /// <summary>The azd value that holds the <c>.agent_configs</c> folder of <paramref name="label"/>.</summary>
    public static string ConfigVariable(string label) => "CONTOSO_CONFIG_" + Key(label);

    /// <summary>The azd value that holds the toolset (1 or 2) of <paramref name="label"/>.</summary>
    public static string ToolsetVariable(string label) => "CONTOSO_TOOLSET_" + Key(label);
}
