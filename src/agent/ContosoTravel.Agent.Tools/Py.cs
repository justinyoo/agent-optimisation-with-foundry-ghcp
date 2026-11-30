using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Python dict semantics over JSON values: <c>dict.get</c>, truthiness, <c>str()</c>, and copies.
/// </summary>
internal static class Py
{
    /// <summary><c>key in obj</c> plus lookup. Like a Python dict built by <c>json.loads</c>, the last duplicate key wins.</summary>
    public static bool TryGet(JsonElement? obj, string key, out JsonElement value)
    {
        if (obj is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(key, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>The value as a string, or null when it is not a JSON string (so it never equals one).</summary>
    public static string? AsString(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary><c>obj.get(key, fallback)</c> for a string field.</summary>
    public static string? GetString(JsonElement? obj, string key, string? fallback) =>
        TryGet(obj, key, out var value) ? AsString(value) : fallback;

    /// <summary><c>obj.get(key, fallback)</c> for a numeric field.</summary>
    public static PyNumber GetNumber(JsonElement obj, string key, int fallback) =>
        TryGet(obj, key, out var value) ? PyNumber.From(value) : PyNumber.Int(fallback);

    /// <summary><c>bool(obj.get(key))</c>.</summary>
    public static bool IsTruthy(JsonElement? obj, string key) => TryGet(obj, key, out var value) && IsTruthy(value);

    /// <summary>Python truthiness: null, false, 0, 0.0, "", [] and {} are false.</summary>
    public static bool IsTruthy(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.String => value.GetString()!.Length > 0,
        JsonValueKind.Number => !PyNumber.From(value).IsZero,
        JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.Object => value.EnumerateObject().Any(),
        _ => false,
    };

    public static bool IsTruthy(JsonNode? node) => node switch
    {
        null => false,
        JsonObject obj => obj.Count > 0,
        JsonArray array => array.Count > 0,
        JsonValue value when value.TryGetValue(out JsonElement element) => IsTruthy(element),
        JsonValue value => value.GetValueKind() switch
        {
            JsonValueKind.False => false,
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => value.TryGetValue(out double number) ? number != 0 : !PyNumber.Parse(value.ToJsonString()).IsZero,
            _ => true,
        },
        _ => true,
    };

    /// <summary>Python's <c>str(obj.get(key))</c>: "None" when missing.</summary>
    public static string Str(JsonElement obj, string key) => TryGet(obj, key, out var value) ? Str(value) : "None";

    /// <summary>
    /// Python's <c>str()</c> for a JSON value. Lists and dicts are written as JSON, which differs from Python's
    /// repr only in quoting; the fixtures never format one into a message.
    /// </summary>
    public static string Str(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!,
        JsonValueKind.Number => PyNumber.From(value).ToString(),
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        JsonValueKind.Null => "None",
        _ => PythonJson.Dumps(ToNode(value), ensureAscii: false),
    };

    /// <summary>A new, mutable copy of a JSON value with dict semantics (the last duplicate key wins, in its first position).</summary>
    public static JsonNode? ToNode(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                var obj = new JsonObject();
                foreach (var property in value.EnumerateObject())
                {
                    obj[property.Name] = ToNode(property.Value);
                }

                return obj;
            case JsonValueKind.Array:
                var array = new JsonArray();
                foreach (var item in value.EnumerateArray())
                {
                    array.Append(ToNode(item));
                }

                return array;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return null;
            default:
                return JsonValue.Create(value);
        }
    }

    /// <summary>A fixture record as a new object, like the dict the Python tools put into a result.</summary>
    public static JsonObject ToObject(JsonElement value) =>
        ToNode(value) as JsonObject ?? throw new InvalidOperationException($"Expected a JSON object but found {value.ValueKind}.");

    /// <summary>The first record whose <c>id</c> equals <paramref name="id"/> (Python's <c>_get(items, "id", id)</c>).</summary>
    public static JsonElement? FindById(IEnumerable<JsonElement> items, string? id)
    {
        foreach (var item in items)
        {
            if (id is not null && GetString(item, "id", null) == id)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>
    /// Adds through the non-generic overload. <c>JsonArray.Add&lt;T&gt;</c> would win overload resolution for
    /// strings and objects, and it needs reflection, which file-based apps turn off.
    /// </summary>
    public static void Append(this JsonArray array, JsonNode? item) => array.Add(item);
}
