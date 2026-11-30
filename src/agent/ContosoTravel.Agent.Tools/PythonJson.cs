using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Writes JSON text exactly as Python's <c>json.dumps</c> does.
/// </summary>
/// <remarks>
/// <para>
/// The tools use it twice: tool results are <c>Dumps(value, ensureAscii: false)</c>, the text the Python agent
/// returned to the model (<c>json.dumps(value, ensure_ascii=False)</c>), and the booking reference hashes
/// <c>Dumps(itinerary, sortKeys: true, itemSeparator: ",", keySeparator: ":")</c>, the canonical form
/// <c>json.dumps(itinerary, sort_keys=True, separators=(",", ":"))</c>. Matching byte for byte keeps the model
/// input and the reservation references identical to the Python agent. The session scripts write their saved JSON
/// files with <c>Dumps(value, indent: 2)</c>, Python's <c>json.dumps(value, indent=2)</c>.
/// </para>
/// <para>
/// Numbers keep Python's int/float distinction. A number parsed from JSON text is a float when the literal has a
/// fraction or an exponent, as in <c>json.loads</c>; a CLR <see cref="double"/> is a float; CLR integers are ints.
/// Floats use Python's <c>repr</c> (<c>26.00</c> becomes <c>26.0</c>, <c>1e16</c> becomes <c>1e+16</c>) and
/// non-finite values become <c>NaN</c>, <c>Infinity</c>, and <c>-Infinity</c>. Keys sort by Unicode code point.
/// With <c>ensureAscii</c>, every character outside U+0020..U+007E is escaped as lowercase <c>\uXXXX</c>
/// (surrogate pairs for characters beyond the BMP); otherwise only quotes, backslashes, and control characters are.
/// </para>
/// </remarks>
public static class PythonJson
{
    /// <summary>Serializes a JSON value like <c>json.dumps(value, ensure_ascii=..., sort_keys=..., separators=(...), indent=...)</c>.</summary>
    /// <param name="value">The value to write.</param>
    /// <param name="ensureAscii">Escape every character outside U+0020..U+007E.</param>
    /// <param name="sortKeys">Write object keys in code point order.</param>
    /// <param name="itemSeparator">The text between items; null is Python's default, <c>", "</c>, or <c>","</c> with <paramref name="indent"/>.</param>
    /// <param name="keySeparator">The text between a key and its value.</param>
    /// <param name="indent">
    /// Null writes everything on one line. A number starts every item of a non-empty array or object on a new line,
    /// indented by that many spaces per level (0 adds the line breaks only); empty ones stay <c>[]</c> and <c>{}</c>.
    /// </param>
    public static string Dumps(
        JsonNode? value,
        bool ensureAscii = true,
        bool sortKeys = false,
        string? itemSeparator = null,
        string keySeparator = ": ",
        int? indent = null)
    {
        ArgumentNullException.ThrowIfNull(keySeparator);
        var writer = new Writer(new StringBuilder(), ensureAscii, sortKeys, itemSeparator ?? (indent is null ? ", " : ","), keySeparator, indent is { } spaces ? Math.Max(0, spaces) : null);
        writer.WriteNode(value, depth: 0);
        return writer.ToString();
    }

    /// <summary>Formats a float as <c>json.dumps</c> does: Python's <c>repr</c>, or <c>NaN</c>/<c>Infinity</c>/<c>-Infinity</c>.</summary>
    public static string FormatFloat(double value) =>
        double.IsNaN(value) ? "NaN"
        : double.IsPositiveInfinity(value) ? "Infinity"
        : double.IsNegativeInfinity(value) ? "-Infinity"
        : PyNumber.Repr(value);

    private sealed class Writer(StringBuilder builder, bool ensureAscii, bool sortKeys, string itemSeparator, string keySeparator, int? indent)
    {
        public void WriteNode(JsonNode? node, int depth)
        {
            switch (node)
            {
                case null:
                    builder.Append("null");
                    break;
                case JsonObject obj:
                    WriteObject(obj, depth);
                    break;
                case JsonArray array:
                    WriteArray(array, depth);
                    break;
                case JsonValue value:
                    WriteValue(value, depth);
                    break;
            }
        }

        public override string ToString() => builder.ToString();

        private void WriteObject(JsonObject obj, int depth)
        {
            if (obj.Count == 0)
            {
                builder.Append("{}");
                return;
            }

            IEnumerable<KeyValuePair<string, JsonNode?>> properties = sortKeys ? obj.OrderBy(p => p.Key, PyText.CodePointOrder) : obj;
            builder.Append('{');
            var first = true;
            foreach (var (key, item) in properties)
            {
                if (!first)
                {
                    builder.Append(itemSeparator);
                }

                first = false;
                NewLine(depth + 1);
                WriteString(key);
                builder.Append(keySeparator);
                WriteNode(item, depth + 1);
            }

            NewLine(depth);
            builder.Append('}');
        }

        private void WriteArray(JsonArray array, int depth)
        {
            if (array.Count == 0)
            {
                builder.Append("[]");
                return;
            }

            builder.Append('[');
            for (var i = 0; i < array.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(itemSeparator);
                }

                NewLine(depth + 1);
                WriteNode(array[i], depth + 1);
            }

            NewLine(depth);
            builder.Append(']');
        }

        // With an indent, every item starts on a new line, and the closing bracket returns to the parent's level.
        private void NewLine(int depth)
        {
            if (indent is { } spaces)
            {
                builder.Append('\n').Append(' ', spaces * depth);
            }
        }

        private void WriteValue(JsonValue value, int depth)
        {
            if (value.TryGetValue(out JsonElement element))
            {
                WriteElement(element, depth);
                return;
            }

            switch (value.GetValueKind())
            {
                case JsonValueKind.String:
                    WriteString(value.GetValue<string>());
                    break;
                case JsonValueKind.True:
                    builder.Append("true");
                    break;
                case JsonValueKind.False:
                    builder.Append("false");
                    break;
                case JsonValueKind.Number when value.TryGetValue(out double number):
                    builder.Append(FormatFloat(number));
                    break;
                case JsonValueKind.Number when value.TryGetValue(out float number):
                    builder.Append(FormatFloat(number));
                    break;
                case JsonValueKind.Number:
                    builder.Append(PyNumber.Parse(value.ToJsonString()).ToString());
                    break;
                default:
                    throw new NotSupportedException($"Cannot write a JSON value of kind {value.GetValueKind()}.");
            }
        }

        private void WriteElement(JsonElement element, int depth)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                case JsonValueKind.Array:
                    WriteNode(Py.ToNode(element), depth);
                    break;
                case JsonValueKind.String:
                    WriteString(element.GetString()!);
                    break;
                case JsonValueKind.Number:
                    var number = PyNumber.From(element);
                    builder.Append(number.IsInt ? number.ToString() : FormatFloat(number.ToDouble()));
                    break;
                case JsonValueKind.True:
                    builder.Append("true");
                    break;
                case JsonValueKind.False:
                    builder.Append("false");
                    break;
                default:
                    builder.Append("null");
                    break;
            }
        }

        private void WriteString(string value)
        {
            builder.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\b':
                        builder.Append("\\b");
                        break;
                    case '\f':
                        builder.Append("\\f");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ' || (ensureAscii && c > '~'))
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');
        }
    }
}
