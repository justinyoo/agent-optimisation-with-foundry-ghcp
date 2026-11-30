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
/// input and the reservation references identical to the Python agent.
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
    /// <summary>Serializes a JSON value like <c>json.dumps(value, ensure_ascii=..., sort_keys=..., separators=(...))</c>.</summary>
    public static string Dumps(
        JsonNode? value,
        bool ensureAscii = true,
        bool sortKeys = false,
        string itemSeparator = ", ",
        string keySeparator = ": ")
    {
        ArgumentNullException.ThrowIfNull(itemSeparator);
        ArgumentNullException.ThrowIfNull(keySeparator);
        var writer = new Writer(new StringBuilder(), ensureAscii, sortKeys, itemSeparator, keySeparator);
        writer.WriteNode(value);
        return writer.ToString();
    }

    /// <summary>Formats a float as <c>json.dumps</c> does: Python's <c>repr</c>, or <c>NaN</c>/<c>Infinity</c>/<c>-Infinity</c>.</summary>
    public static string FormatFloat(double value) =>
        double.IsNaN(value) ? "NaN"
        : double.IsPositiveInfinity(value) ? "Infinity"
        : double.IsNegativeInfinity(value) ? "-Infinity"
        : PyNumber.Repr(value);

    private sealed class Writer(StringBuilder builder, bool ensureAscii, bool sortKeys, string itemSeparator, string keySeparator)
    {
        public void WriteNode(JsonNode? node)
        {
            switch (node)
            {
                case null:
                    builder.Append("null");
                    break;
                case JsonObject obj:
                    WriteObject(obj);
                    break;
                case JsonArray array:
                    WriteArray(array);
                    break;
                case JsonValue value:
                    WriteValue(value);
                    break;
            }
        }

        public override string ToString() => builder.ToString();

        private void WriteObject(JsonObject obj)
        {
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
                WriteString(key);
                builder.Append(keySeparator);
                WriteNode(item);
            }

            builder.Append('}');
        }

        private void WriteArray(JsonArray array)
        {
            builder.Append('[');
            for (var i = 0; i < array.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(itemSeparator);
                }

                WriteNode(array[i]);
            }

            builder.Append(']');
        }

        private void WriteValue(JsonValue value)
        {
            if (value.TryGetValue(out JsonElement element))
            {
                WriteElement(element);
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

        private void WriteElement(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                case JsonValueKind.Array:
                    WriteNode(Py.ToNode(element));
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
