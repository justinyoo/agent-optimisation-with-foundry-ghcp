// JSON Lines files for the file-based apps in src/scripts and src/training: `#:include _common/JsonLines.cs`
// plus the ContosoTravel.Shared `#:project` directive.
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>
/// Reads and writes JSON Lines files: UTF-8 without a byte order mark, one compact object per line, <c>\n</c> line
/// endings, and non-ASCII text as-is, like Python's <c>json.dumps(row, ensure_ascii=False) + "\n"</c>.
/// </summary>
/// <remarks>Rows are serialized with <see cref="ContosoJson.Options"/>, so C# property names become snake_case.</remarks>
public static class JsonLines
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly Lock AppendLock = new();

    /// <summary>Reads every non-blank line as a JSON object.</summary>
    /// <exception cref="InvalidDataException">A line is not a JSON object; the message starts with <c>path:line:</c>.</exception>
    public static List<JsonObject> Read(string path) =>
        ReadLines(path, line => JsonNode.Parse(line) as JsonObject ?? throw new JsonException("Expected a JSON object."));

    /// <summary>Reads every non-blank line as <typeparamref name="T"/> with <see cref="ContosoJson.Options"/>.</summary>
    /// <exception cref="InvalidDataException">A line does not match <typeparamref name="T"/>; the message starts with <c>path:line:</c>.</exception>
    public static List<T> Read<T>(string path) =>
        ReadLines(path, line => (T)(JsonSerializer.Deserialize(line, ContosoJson.Options.GetTypeInfo(typeof(T)))
            ?? throw new JsonException("Expected a JSON object, not null.")));

    /// <summary>Replaces the file with one line per row, creating its folder when needed.</summary>
    public static void Write(string path, IEnumerable<object> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.Append(ToLine(row)).Append('\n');
        }

        File.WriteAllText(PrepareFolder(path), text.ToString(), Utf8);
    }

    /// <summary>Adds one line, creating the file and its folder when needed. Safe to call from parallel tasks.</summary>
    public static void Append(string path, object row)
    {
        var line = ToLine(row) + "\n";
        lock (AppendLock)
        {
            File.AppendAllText(PrepareFolder(path), line, Utf8);
        }
    }

    /// <summary>Serializes one row as compact JSON without a line ending.</summary>
    public static string ToLine(object row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return JsonSerializer.Serialize(row, ContosoJson.Options.GetTypeInfo(row.GetType()));
    }

    private static List<T> ReadLines<T>(string path, Func<string, T> parse)
    {
        var rows = new List<T>();
        var number = 0;
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                rows.Add(parse(line));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path}:{number}: {ex.Message}", ex);
            }
        }

        return rows;
    }

    private static string PrepareFolder(string path)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        return fullPath;
    }
}
