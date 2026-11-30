using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Shared;

/// <summary>
/// Reads JSON with the semantics the Python originals applied to <c>json.loads</c> results, so the ports decide the
/// same way: <c>dict.get</c>, truthiness, <c>value or []</c>, and last-wins repeated keys.
/// </summary>
internal static class PythonValues
{
    /// <summary><c>value.get(name)</c>: null when the value is not an object or has no such property; JSON null stays an element.</summary>
    public static JsonElement? Get(JsonElement? value, string name) =>
        value is { ValueKind: JsonValueKind.Object } json && json.TryGetProperty(name, out var property) ? property : null;

    /// <summary>Python's <c>bool(value)</c>, where a missing value counts as <c>None</c>.</summary>
    public static bool IsTruthy(JsonElement? value) => value?.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => value.Value.GetRawText().Length > 2,
        JsonValueKind.Number => double.Parse(value.Value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture) != 0,
        JsonValueKind.Array => value.Value.GetArrayLength() > 0,
        JsonValueKind.Object => value.Value.EnumerateObject().MoveNext(),
        _ => false,
    };

    /// <summary>The value when it is a JSON string; otherwise null.</summary>
    public static string? String(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } text ? Unescape(text) : null;

    /// <summary>
    /// Text for a value Python passed through or turned into <c>str(value)</c>: a string as is, null for a missing
    /// value or JSON null, and compact JSON for anything else.
    /// </summary>
    public static string? Text(JsonElement? value) => value?.ValueKind switch
    {
        null or JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => Unescape(value.Value),
        JsonValueKind.Object or JsonValueKind.Array => ToNode(value.Value)!.ToJsonString(ContosoJson.Options),
        _ => value.Value.GetRawText(),
    };

    /// <summary>
    /// What Python iterates for <c>value or []</c>: the items of an array, or a non-empty string as one item.
    /// Python would iterate a string's characters or an object's keys; neither is a list of IDs or decisions.
    /// </summary>
    public static IEnumerable<JsonElement> Items(JsonElement? value) => value?.ValueKind switch
    {
        JsonValueKind.Array => value.Value.EnumerateArray(),
        JsonValueKind.String when IsTruthy(value) => [value.Value],
        _ => [],
    };

    /// <summary><see cref="Items"/> as text; items that are not strings become compact JSON, so none is lost.</summary>
    public static IEnumerable<string> Texts(JsonElement? value) => Items(value).Select(item => Text(item) ?? "null");

    /// <summary>
    /// A deep copy as <see cref="JsonNode"/>, with JSON null as null. A repeated property name keeps its first
    /// position and its last value, like a dictionary built by Python's <c>json.loads</c>.
    /// </summary>
    public static JsonNode? ToNode(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                return ToObject(value);
            case JsonValueKind.Array:
                var array = new JsonArray();
                foreach (var item in value.EnumerateArray())
                {
                    JsonNode? node = ToNode(item);
                    array.Add(node);
                }

                return array;
            case JsonValueKind.String:
                return JsonValue.Create(Unescape(value));
            case JsonValueKind.Number:
                return JsonValue.Create(value.Clone());
            case JsonValueKind.True:
                return JsonValue.Create(true);
            case JsonValueKind.False:
                return JsonValue.Create(false);
            default:
                return null;
        }
    }

    /// <summary><see cref="ToNode"/> for an object.</summary>
    public static JsonObject ToObject(JsonElement value)
    {
        var json = new JsonObject();
        foreach (var property in value.EnumerateObject())
        {
            json[property.Name] = ToNode(property.Value);
        }

        return json;
    }

    /// <summary>Parses text into a standalone element.</summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    public static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>Reads a UTF-8 JSON file.</summary>
    /// <exception cref="InvalidDataException">The file is not valid JSON; the message starts with the path.</exception>
    public static JsonElement ReadFile(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        try
        {
            return Parse(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }
    }

    private static string Unescape(JsonElement text)
    {
        try
        {
            return text.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // An escaped lone surrogate cannot become a .NET string; keep the JSON escapes instead of failing.
            return text.GetRawText()[1..^1];
        }
    }
}

/// <summary>Formats values the way Python's <c>repr</c> does, for messages that match the Python originals.</summary>
internal static class PythonRepr
{
    /// <summary><c>repr(value)</c> of a string, or <c>None</c>.</summary>
    public static string Str(string? value)
    {
        if (value is null)
        {
            return "None";
        }

        var quote = value.Contains('\'') && !value.Contains('"') ? '"' : '\'';
        var text = new StringBuilder().Append(quote);
        foreach (var character in value)
        {
            switch (character)
            {
                case '\\': text.Append(@"\\"); break;
                case '\n': text.Append(@"\n"); break;
                case '\r': text.Append(@"\r"); break;
                case '\t': text.Append(@"\t"); break;
                default:
                    if (character == quote)
                    {
                        text.Append('\\').Append(character);
                    }
                    else if (character < 0x20 || character is >= (char)0x7f and <= (char)0x9f)
                    {
                        text.Append(CultureInfo.InvariantCulture, $"\\x{(int)character:x2}");
                    }
                    else
                    {
                        text.Append(character);
                    }

                    break;
            }
        }

        return text.Append(quote).ToString();
    }

    /// <summary><c>repr</c> of a dictionary of counts, such as <c>{'easy': 12, None: 1}</c>.</summary>
    public static string Dict(IEnumerable<(string? Key, int Count)> counts) =>
        "{" + string.Join(", ", counts.Select(pair => $"{Str(pair.Key)}: {pair.Count.ToString(CultureInfo.InvariantCulture)}")) + "}";

    /// <summary><c>repr</c> of a list of strings, such as <c>['Toronto', 'YYZ']</c>.</summary>
    public static string List(IEnumerable<string> items) => "[" + string.Join(", ", items.Select(item => Str(item))) + "]";
}
