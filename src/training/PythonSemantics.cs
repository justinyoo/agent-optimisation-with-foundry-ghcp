// Python behaviors for src/training/trace-dataset.cs (`#:include PythonSemantics.cs`). It carries no #: directives,
// so the test project compiles it as a plain source.
using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using ContosoTravel.Scripts;

namespace ContosoTravel.Training;

/// <summary>
/// The Python behaviors <c>src/training/trace_dataset.py</c> relied on, so the port reads, decides, and writes the same
/// way: <c>read_text</c> and <c>json.loads</c>, <c>dict.get</c>, truthiness, <c>str()</c>, <c>int()</c>,
/// <c>float()</c>, string folding and ordering, and the <c>json.dumps</c> layouts.
/// </summary>
/// <remarks>
/// A value that Python's script only handled by accident (a list where text belongs, for example) is an error here
/// rather than a reproduction of Python's incidental behavior; a crash there is an exit code of 1 here as well.
/// </remarks>
internal static class PythonSemantics
{
    // Every code point whose Python 3.12 str.casefold() (Unicode 15.0 full case folding) differs from .NET's invariant
    // lowercase, other than the Cherokee letters that CaseFold handles itself: "code point=folded code points".
    private const string FoldTable = """
        00B5=03BC 00DF=0073,0073 0130=0069,0307 0149=02BC,006E 017F=0073 01F0=006A,030C 0345=03B9 0390=03B9,0308,0301
        03B0=03C5,0308,0301 03C2=03C3 03D0=03B2 03D1=03B8 03D5=03C6 03D6=03C0 03F0=03BA 03F1=03C1 03F5=03B5
        0587=0565,0582 1C80=0432 1C81=0434 1C82=043E 1C83=0441 1C84=0442 1C85=0442 1C86=044A 1C87=0463 1C88=A64B
        1E96=0068,0331 1E97=0074,0308 1E98=0077,030A 1E99=0079,030A 1E9A=0061,02BE 1E9B=1E61 1E9E=0073,0073
        1F50=03C5,0313 1F52=03C5,0313,0300 1F54=03C5,0313,0301 1F56=03C5,0313,0342 1F80=1F00,03B9 1F81=1F01,03B9
        1F82=1F02,03B9 1F83=1F03,03B9 1F84=1F04,03B9 1F85=1F05,03B9 1F86=1F06,03B9 1F87=1F07,03B9 1F88=1F00,03B9
        1F89=1F01,03B9 1F8A=1F02,03B9 1F8B=1F03,03B9 1F8C=1F04,03B9 1F8D=1F05,03B9 1F8E=1F06,03B9 1F8F=1F07,03B9
        1F90=1F20,03B9 1F91=1F21,03B9 1F92=1F22,03B9 1F93=1F23,03B9 1F94=1F24,03B9 1F95=1F25,03B9 1F96=1F26,03B9
        1F97=1F27,03B9 1F98=1F20,03B9 1F99=1F21,03B9 1F9A=1F22,03B9 1F9B=1F23,03B9 1F9C=1F24,03B9 1F9D=1F25,03B9
        1F9E=1F26,03B9 1F9F=1F27,03B9 1FA0=1F60,03B9 1FA1=1F61,03B9 1FA2=1F62,03B9 1FA3=1F63,03B9 1FA4=1F64,03B9
        1FA5=1F65,03B9 1FA6=1F66,03B9 1FA7=1F67,03B9 1FA8=1F60,03B9 1FA9=1F61,03B9 1FAA=1F62,03B9 1FAB=1F63,03B9
        1FAC=1F64,03B9 1FAD=1F65,03B9 1FAE=1F66,03B9 1FAF=1F67,03B9 1FB2=1F70,03B9 1FB3=03B1,03B9 1FB4=03AC,03B9
        1FB6=03B1,0342 1FB7=03B1,0342,03B9 1FBC=03B1,03B9 1FBE=03B9 1FC2=1F74,03B9 1FC3=03B7,03B9 1FC4=03AE,03B9
        1FC6=03B7,0342 1FC7=03B7,0342,03B9 1FCC=03B7,03B9 1FD2=03B9,0308,0300 1FD3=03B9,0308,0301 1FD6=03B9,0342
        1FD7=03B9,0308,0342 1FE2=03C5,0308,0300 1FE3=03C5,0308,0301 1FE4=03C1,0313 1FE6=03C5,0342 1FE7=03C5,0308,0342
        1FF2=1F7C,03B9 1FF3=03C9,03B9 1FF4=03CE,03B9 1FF6=03C9,0342 1FF7=03C9,0342,03B9 1FFC=03C9,03B9 FB00=0066,0066
        FB01=0066,0069 FB02=0066,006C FB03=0066,0066,0069 FB04=0066,0066,006C FB05=0073,0074 FB06=0073,0074
        FB13=0574,0576 FB14=0574,0565 FB15=0574,056B FB16=057E,0576 FB17=0574,056D
        """;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly FrozenDictionary<int, string> Folds = FoldTable
        .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        .Select(entry => entry.Split('='))
        .ToFrozenDictionary(
            entry => Hex(entry[0]),
            entry => string.Concat(entry[1].Split(',').Select(code => char.ConvertFromUtf32(Hex(code)))));

    /// <summary>Python string ordering: by Unicode code point, so a surrogate pair sorts after U+FFFF.</summary>
    public static IComparer<string> CodePointOrder { get; } = Comparer<string>.Create(Compare);

    /// <summary>UTF-8 that throws on bytes or text it cannot convert, as Python's <c>"utf-8"</c> codec does.</summary>
    public static Encoding Utf8 => StrictUtf8;

    /// <summary>
    /// <c>Path(path).read_text(encoding="utf-8")</c>: strict UTF-8 that keeps a byte order mark as U+FEFF, and universal
    /// newlines, so <c>\r\n</c> and <c>\r</c> read as <c>\n</c>.
    /// </summary>
    /// <exception cref="ScriptException">The file cannot be read or is not UTF-8.</exception>
    public static string ReadText(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ScriptException(ex.Message);
        }

        try
        {
            return StrictUtf8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        }
        catch (DecoderFallbackException ex)
        {
            throw new ScriptException($"{path} is not UTF-8 text: {ex.Message}");
        }
    }

    /// <summary><c>json.loads(Path(path).read_text(encoding="utf-8"))</c>. A leading byte order mark is skipped, which Python rejected.</summary>
    /// <exception cref="ScriptException">The file cannot be read or is not JSON.</exception>
    public static JsonNode? ReadJson(string path) => ParseJson(WithoutByteOrderMark(ReadText(path)), path);

    /// <summary>
    /// The Python script's <c>_load_jsonl</c>: <c>json.loads</c> of every line that is not blank. Each row must be an
    /// object, as every use of a row assumed. A leading byte order mark is skipped, which Python rejected.
    /// </summary>
    /// <exception cref="ScriptException">The file cannot be read, or a line is not a JSON object; the message starts with <c>path:line</c>.</exception>
    public static List<JsonObject> ReadJsonLines(string path)
    {
        var rows = new List<JsonObject>();
        var lines = WithoutByteOrderMark(ReadText(path)).Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (Strip(lines[i]).Length == 0)
            {
                continue;
            }

            var source = $"{path}:{i + 1}";
            rows.Add(ParseJson(lines[i], source) as JsonObject ?? throw new ScriptException($"{source}: expected a JSON object."));
        }

        return rows;
    }

    /// <summary>
    /// <c>json.loads(text)</c> as mutable nodes. Numbers keep their literal, so ints stay ints and floats print as
    /// Python prints them, and a repeated key keeps its first position and its last value, like a Python dict.
    /// </summary>
    /// <exception cref="ScriptException">The text is not JSON; the message starts with <paramref name="source"/>.</exception>
    public static JsonNode? ParseJson(string text, string source)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            return ToNode(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new ScriptException($"{source} is not valid JSON: {ex.Message}");
        }
    }

    /// <summary>Writes UTF-8 text without a byte order mark, creating the folder first, like <c>mkdir(parents=True)</c> plus <c>write_text</c> on Linux.</summary>
    public static void WriteText(string path, string text)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, text, StrictUtf8);
    }

    /// <summary><c>json.dumps(value, indent=2)</c>: ASCII only, two-space indents, <c>","</c> at line ends, and <c>": "</c> after keys.</summary>
    public static string DumpsIndented(JsonNode? value)
    {
        var text = new StringBuilder();
        WriteIndented(text, value, 0);
        return text.ToString();
    }

    /// <summary><c>dict.get(key)</c>: the value, or null when <paramref name="value"/> is not an object or has no such key.</summary>
    public static JsonNode? Get(JsonNode? value, string key) =>
        value is JsonObject obj && obj.TryGetPropertyValue(key, out var item) ? item : null;

    /// <summary><c>dict[key]</c>: the value, which may be JSON null. A missing key is an error, as Python's <c>KeyError</c> was.</summary>
    /// <exception cref="ScriptException"><paramref name="obj"/> has no <paramref name="key"/>; the message names <paramref name="owner"/>.</exception>
    public static JsonNode? Field(JsonObject obj, string key, string owner) =>
        obj.TryGetPropertyValue(key, out var value) ? value : throw new ScriptException($"{owner} has no \"{key}\" field.");

    /// <summary><c>dict.get(key, fallback)</c> as a copy that can join another document.</summary>
    public static JsonNode? CopyOr(JsonObject obj, string key, JsonNode? fallback) =>
        obj.TryGetPropertyValue(key, out var value) ? Copy(value) : fallback;

    /// <summary>A deep copy, because a node can only have one parent.</summary>
    public static JsonNode? Copy(JsonNode? value) => value?.DeepClone();

    /// <summary>The text of a JSON string, or null for any other value.</summary>
    public static string? AsString(JsonNode? value) =>
        value is JsonValue text && text.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : null;

    /// <summary>True when the value is the JSON string <paramref name="expected"/>, as Python's <c>value == "expected"</c>.</summary>
    public static bool IsString(JsonNode? value, string expected) => AsString(value) == expected;

    /// <summary>Python's <c>==</c> for two <c>json.loads</c> values: <c>1 == 1.0</c>, and objects compare without key order.</summary>
    public static bool Equal(JsonNode? left, JsonNode? right) => JsonNode.DeepEquals(left, right);

    /// <summary>Python's <c>bool(value)</c>: null, false, 0, 0.0, <c>""</c>, <c>[]</c>, and <c>{}</c> are false.</summary>
    public static bool IsTruthy(JsonNode? value) => value switch
    {
        null => false,
        JsonObject obj => obj.Count > 0,
        JsonArray array => array.Count > 0,
        _ => value.GetValueKind() switch
        {
            JsonValueKind.String => value.GetValue<string>().Length > 0,
            JsonValueKind.Number => double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture) != 0,
            JsonValueKind.True => true,
            _ => false,
        },
    };

    /// <summary>
    /// Python's <c>str(value)</c>: text as is, <c>None</c>, <c>True</c>, <c>False</c>, and numbers as Python prints
    /// them. Lists and objects come out as JSON text, where Python printed their repr.
    /// </summary>
    public static string Str(JsonNode? value) => value?.GetValueKind() switch
    {
        null => "None",
        JsonValueKind.String => value.GetValue<string>(),
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        _ => PythonJson.Dumps(value, ensureAscii: false),
    };

    /// <summary>
    /// A number as Python's arithmetic sees a <c>json.loads</c> value: <c>true</c> and <c>false</c> are the ints 1 and 0,
    /// and a literal with a fraction or an exponent is a float. Null for anything else.
    /// </summary>
    public static (double Value, bool IsInt)? Number(JsonNode? value)
    {
        switch (value?.GetValueKind())
        {
            case JsonValueKind.True:
                return (1, true);
            case JsonValueKind.False:
                return (0, true);
            case JsonValueKind.Number:
                var literal = value.ToJsonString();
                return (double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture), literal.AsSpan().IndexOfAny('.', 'e', 'E') < 0);
            default:
                return null;
        }
    }

    /// <summary>Python's <c>float(value)</c> for a number, a boolean, or numeric text.</summary>
    /// <exception cref="ScriptException">The value is not a number; the message names <paramref name="what"/>.</exception>
    public static double ToFloat(JsonNode? value, string what) =>
        Number(value)?.Value
        ?? (AsString(value) is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ScriptException($"{what} must be a number."));

    /// <summary>Python's <c>int(value)</c> for a number (floats are truncated), a boolean, or whole-number text.</summary>
    /// <exception cref="ScriptException">The value is not a whole number; the message names <paramref name="what"/>.</exception>
    public static long ToInt(JsonNode? value, string what)
    {
        if (Number(value) is { } number && double.IsFinite(number.Value))
        {
            return (long)Math.Truncate(number.Value);
        }

        return AsString(value) is { } text && long.TryParse(Strip(text), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : throw new ScriptException($"{what} must be a whole number.");
    }

    /// <summary>Python's <c>str(float)</c>: the shortest repr, such as <c>0.5</c> or <c>1.0</c>, or <c>inf</c> and <c>nan</c>.</summary>
    public static string FloatStr(double value) =>
        double.IsNaN(value) ? "nan" : double.IsInfinity(value) ? (value > 0 ? "inf" : "-inf") : PythonJson.FormatFloat(value);

    /// <summary>Python's <c>repr()</c> of a string, such as <c>'numbers'</c>, for messages that quote dictionary keys.</summary>
    public static string Repr(string text)
    {
        var quote = text.Contains('\'', StringComparison.Ordinal) && !text.Contains('"', StringComparison.Ordinal) ? '"' : '\'';
        var repr = new StringBuilder().Append(quote);
        foreach (var rune in text.EnumerateRunes())
        {
            switch (rune.Value)
            {
                case '\\':
                    repr.Append(@"\\");
                    break;
                case '\n':
                    repr.Append(@"\n");
                    break;
                case '\r':
                    repr.Append(@"\r");
                    break;
                case '\t':
                    repr.Append(@"\t");
                    break;
                default:
                    if (rune.Value == quote)
                    {
                        repr.Append('\\').Append(quote);
                    }
                    else if (rune.Value == ' ' || Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format
                        or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.SpaceSeparator))
                    {
                        repr.Append(rune.ToString());
                    }
                    else
                    {
                        repr.Append(rune.Value switch
                        {
                            < 0x100 => $"\\x{rune.Value:x2}",
                            < 0x10000 => $"\\u{rune.Value:x4}",
                            _ => $"\\U{rune.Value:x8}",
                        });
                    }

                    break;
            }
        }

        return repr.Append(quote).ToString();
    }

    /// <summary>Python's <c>str.isspace()</c> for one UTF-16 unit: .NET whitespace plus the separators U+001C..U+001F.</summary>
    public static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f';

    /// <summary><c>text.strip()</c>.</summary>
    public static string Strip(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && IsSpace(text[start]))
        {
            start++;
        }

        while (end > start && IsSpace(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }

    /// <summary><c>" ".join(text.casefold().split())</c>: the form in which the Python script compared and hashed prompts.</summary>
    public static string Normalized(string text)
    {
        var words = new List<string>();
        var folded = CaseFold(text);
        var start = -1;
        for (var i = 0; i <= folded.Length; i++)
        {
            if (i < folded.Length && !IsSpace(folded[i]))
            {
                start = start < 0 ? i : start;
            }
            else if (start >= 0)
            {
                words.Add(folded[start..i]);
                start = -1;
            }
        }

        return string.Join(' ', words);
    }

    /// <summary>
    /// Python's <c>str.casefold()</c>: full Unicode case folding, so <c>"Straße"</c> and <c>"STRASSE"</c> fold alike.
    /// .NET has no case folding API, so the folds that differ from its invariant lowercase come from a table.
    /// </summary>
    public static string CaseFold(string text)
    {
        var folded = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsSurrogate(text[i]) && !char.IsSurrogatePair(text, i))
            {
                folded.Append(text[i]);
                continue;
            }

            var value = char.ConvertToUtf32(text, i);
            i += value > 0xFFFF ? 1 : 0;
            if (value is >= 0x13A0 and <= 0x13F5)
            {
                // Cherokee folds to the capital letters, the reverse of every other script.
                folded.Append((char)value);
            }
            else if (value is >= 0x13F8 and <= 0x13FD)
            {
                folded.Append((char)(value - 8));
            }
            else if (value is >= 0xAB70 and <= 0xABBF)
            {
                folded.Append((char)(value - 0xAB70 + 0x13A0));
            }
            else if (Folds.TryGetValue(value, out var mapped))
            {
                folded.Append(mapped);
            }
            else
            {
                folded.Append(Rune.ToLowerInvariant(new Rune(value)).ToString());
            }
        }

        return folded.ToString();
    }

    /// <summary><c>text[:count]</c>: Python counts code points, so a surrogate pair is one character.</summary>
    public static string Prefix(string text, int count)
    {
        var end = 0;
        for (var taken = 0; taken < count && end < text.Length; taken++)
        {
            end += char.IsSurrogatePair(text, end) ? 2 : 1;
        }

        return text[..end];
    }

    /// <summary>Python's string comparison: by code point rather than by UTF-16 unit.</summary>
    public static int Compare(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return left is null ? (right is null ? 0 : -1) : 1;
        }

        int i = 0, j = 0;
        while (i < left.Length && j < right.Length)
        {
            var a = NextCodePoint(left, ref i);
            var b = NextCodePoint(right, ref j);
            if (a != b)
            {
                return a < b ? -1 : 1;
            }
        }

        return i < left.Length ? 1 : j < right.Length ? -1 : 0;
    }

    private static JsonNode? ToNode(JsonElement value)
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
                return new JsonArray([.. value.EnumerateArray().Select(ToNode)]);
            case JsonValueKind.String:
                return JsonValue.Create(value.GetString());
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

    // Python's encoder with indent: an empty object or list stays "{}" or "[]".
    private static void WriteIndented(StringBuilder text, JsonNode? value, int level)
    {
        IEnumerable<(string? Key, JsonNode? Value)> items;
        char close;
        switch (value)
        {
            case JsonObject { Count: > 0 } obj:
                text.Append('{');
                close = '}';
                items = obj.Select(pair => ((string?)pair.Key, pair.Value));
                break;
            case JsonArray { Count: > 0 } array:
                text.Append('[');
                close = ']';
                items = array.Select(item => ((string?)null, item));
                break;
            default:
                text.Append(PythonJson.Dumps(value));
                return;
        }

        var first = true;
        foreach (var (key, item) in items)
        {
            text.Append(first ? "\n" : ",\n").Append(' ', 2 * (level + 1));
            if (key is not null)
            {
                text.Append(PythonJson.Dumps(JsonValue.Create(key))).Append(": ");
            }

            WriteIndented(text, item, level + 1);
            first = false;
        }

        text.Append('\n').Append(' ', 2 * level).Append(close);
    }

    private static string WithoutByteOrderMark(string text) => text.StartsWith('\uFEFF') ? text[1..] : text;

    private static int Hex(string code) => int.Parse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static int NextCodePoint(string text, ref int index)
    {
        if (char.IsSurrogatePair(text, index))
        {
            index += 2;
            return char.ConvertToUtf32(text, index - 2);
        }

        return text[index++];
    }
}
