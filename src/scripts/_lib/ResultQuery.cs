// Result output with `--query` for the file-based apps in src/scripts: `#:include _lib/ResultQuery.cs` next to
// _common/ConsoleOutput.cs.
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>
/// Writes an app's result: one compact JSON line on stdout, or with <c>--query a,b</c> only the named top-level fields
/// as plain text, one line each, so bash can read values without <c>jq</c> (D8) and PowerShell can use either form.
/// </summary>
/// <remarks>
/// A string prints as is, null or a missing value as an empty line, and anything else as compact JSON
/// (<c>true</c>, <c>3</c>, <c>["a"]</c>).
/// </remarks>
public static class ResultQuery
{
    /// <summary>The help text of the <c>--query</c> option.</summary>
    public const string Description =
        "Print only these top-level result fields, one per line (comma-separated), instead of the JSON line.";

    /// <summary>Writes <paramref name="result"/> as the JSON line, or the fields named in <paramref name="query"/>.</summary>
    /// <exception cref="ScriptException">The query names a field the result does not have (exit code 2).</exception>
    public static void Write(JsonObject result, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            ConsoleOutput.Result(result);
            return;
        }

        Console.Out.Write(Format(result, query));
        Console.Out.Flush();
    }

    /// <summary>The fields of <paramref name="query"/> as text lines, each ending with <c>\n</c>.</summary>
    /// <exception cref="ScriptException">The query is empty or names an unknown field (exit code 2).</exception>
    public static string Format(JsonObject result, string query)
    {
        ArgumentNullException.ThrowIfNull(result);
        var fields = query.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length == 0)
        {
            throw new ScriptException("--query needs at least one field name.", exitCode: 2);
        }

        var unknown = fields.Where(field => !result.ContainsKey(field)).ToList();
        if (unknown.Count > 0)
        {
            throw new ScriptException(
                $"Unknown --query field {string.Join(", ", unknown)}. Fields: {string.Join(", ", result.Select(pair => pair.Key))}.",
                exitCode: 2);
        }

        return string.Concat(fields.Select(field => Text(result[field]) + "\n"));
    }

    private static string Text(JsonNode? node) => node switch
    {
        null => "",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        _ => node.ToJsonString(ContosoJson.Options),
    };
}
