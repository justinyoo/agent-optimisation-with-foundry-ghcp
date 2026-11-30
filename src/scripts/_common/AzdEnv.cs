// azd environment values for the file-based apps in src/scripts and src/training: `#:include _common/AzdEnv.cs`
// next to ConsoleOutput.cs and Cli.cs, plus the ContosoTravel.Shared `#:project` directive.
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>
/// The values of one azd environment, read once with <c>azd env get-values -o json</c>.
/// </summary>
/// <remarks>
/// <para>
/// Lookups check the azd values first and then the process environment variable of the same name, so a value
/// recorded with <c>azd env set</c> wins over an exported shell variable. Inside azd hooks the two agree because azd
/// passes its values to hook processes. Empty strings count as missing. Values are never written to the console;
/// messages name keys only.
/// </para>
/// <para>
/// The environment is the one named by the <c>AZURE_ENV_NAME</c> environment variable (azd sets it for hooks), or
/// else the default environment from <c>azd env list</c>. azd always gets <c>-e &lt;name&gt;</c>: without it,
/// <c>azd env get-values</c> creates a new environment when none is selected.
/// </para>
/// </remarks>
public sealed class AzdEnv
{
    private const string SelectHint = "Run from the repository folder and select the session environment first: azd env select <name>";
    private static readonly Lazy<AzdEnv> CurrentEnvironment = new(() => Load());
    private readonly IReadOnlyDictionary<string, string> values;

    internal AzdEnv(string? name, string? stateDirectory, IReadOnlyDictionary<string, string> values, string? error)
    {
        Name = name;
        StateDirectory = stateDirectory;
        this.values = values;
        Error = error;
    }

    /// <summary>The environment of the azd project around the current directory, read on first use and then reused.</summary>
    /// <remarks>Call <see cref="Load"/> for a fresh snapshot after <c>azd env set</c>.</remarks>
    public static AzdEnv Current => CurrentEnvironment.Value;

    /// <summary>The environment name, when known.</summary>
    public string? Name { get; }

    /// <summary>The environment's private folder, <c>.azure/&lt;name&gt;</c>, for files that stay out of Git.</summary>
    public string? StateDirectory { get; }

    /// <summary>Why the azd values could not be read, or null when they were.</summary>
    public string? Error { get; }

    /// <summary>True when the azd values were read.</summary>
    public bool IsLoaded => Error is null;

    /// <summary>The names of the azd values; never the values.</summary>
    public IEnumerable<string> Keys => values.Keys;

    /// <summary>Reads the environment of the azd project that contains <paramref name="workingDirectory"/> (the current directory when null).</summary>
    /// <remarks>Does not throw when azd fails: <see cref="Error"/> explains why, and lookups fall back to environment variables.</remarks>
    public static AzdEnv Load(string? workingDirectory = null)
    {
        var requested = Environment.GetEnvironmentVariable("AZURE_ENV_NAME") is { Length: > 0 } fromHook ? fromHook : null;
        var options = new CliOptions { WorkingDirectory = workingDirectory, Timeout = TimeSpan.FromMinutes(1) };
        try
        {
            var list = Cli.Run("azd", ["env", "list", "-o", "json", "--no-prompt"], options);
            if (!list.Succeeded)
            {
                return Unavailable(requested, list.FailureMessage());
            }

            var selected = (list.ParseJson() as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(environment => requested is null ? IsTrue(environment["IsDefault"]) : Text(environment["Name"]) == requested);
            if (selected is null || Text(selected["Name"]) is not { } name)
            {
                return Unavailable(requested, requested is null
                    ? "No azd environment is selected in this project."
                    : $"The azd environment '{requested}' named by AZURE_ENV_NAME does not exist in this project.");
            }

            var result = Cli.Run("azd", ["env", "get-values", "-o", "json", "-e", name, "--no-prompt"], options);
            if (!result.Succeeded)
            {
                return Unavailable(name, result.FailureMessage());
            }

            if (result.ParseJson() is not JsonObject json)
            {
                return Unavailable(name, "azd env get-values did not print a JSON object.");
            }

            var values = json.ToDictionary(
                pair => pair.Key,
                pair => pair.Value is JsonValue value && value.TryGetValue(out string? text) ? text : pair.Value?.ToJsonString() ?? "",
                StringComparer.Ordinal);
            return new AzdEnv(name, Text(selected["DotEnvPath"]) is { } dotEnv ? Path.GetDirectoryName(dotEnv) : null, values, error: null);
        }
        catch (ScriptException ex)
        {
            return Unavailable(requested, ex.Message);
        }
    }

    /// <summary>Returns the value of <paramref name="key"/>, or null when neither azd nor the process environment has one.</summary>
    public string? TryGet(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (values.TryGetValue(key, out var value) && value.Length > 0)
        {
            return value;
        }

        return Environment.GetEnvironmentVariable(key) is { Length: > 0 } variable ? variable : null;
    }

    /// <summary>Returns the value of <paramref name="key"/>, or <paramref name="defaultValue"/> when it is missing.</summary>
    public string Get(string key, string defaultValue) => TryGet(key) ?? defaultValue;

    /// <summary>Returns the value of <paramref name="key"/>, or throws <see cref="AzdEnvException"/> (exit code 2) naming the key and the fix.</summary>
    public string Require(string key) => TryGet(key) ?? throw new AzdEnvException(IsLoaded
        ? $"{key} is not set in azd environment '{Name}'. Run the setup step that records it, or set it with: azd env set {key} <value>"
        : $"{key} is not set, and the azd environment could not be read: {Error} {SelectHint}");

    /// <summary>Returns this environment, or throws <see cref="AzdEnvException"/> (exit code 2) when the azd values could not be read.</summary>
    public AzdEnv EnsureLoaded() => IsLoaded ? this : throw new AzdEnvException($"The azd environment could not be read: {Error} {SelectHint}");

    private static AzdEnv Unavailable(string? name, string error)
    {
        error = error.Trim();
        return new AzdEnv(name, null, new Dictionary<string, string>(), error.EndsWith('.') ? error : error + ".");
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && text.Length > 0 ? text : null;

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;
}

/// <summary>A required azd value is missing, or the azd environment could not be read. Exit code 2.</summary>
public sealed class AzdEnvException(string message) : ScriptException(message, exitCode: 2);
