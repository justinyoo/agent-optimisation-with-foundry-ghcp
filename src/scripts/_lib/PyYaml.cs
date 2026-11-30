// PyYAML-compatible YAML for the file-based apps in src/scripts: `#:include _lib/PyYaml.cs` with the YamlDotNet
// `#:package` directive and the ContosoTravel.Agent.Tools `#:project` directive (for PythonJson.FormatFloat).
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContosoTravel.Agent.Tools;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace ContosoTravel.Scripts;

/// <summary>
/// Reads and writes YAML the way PyYAML 6 does with <c>yaml.safe_load(text)</c> and
/// <c>yaml.safe_dump(data, sort_keys=False)</c>, for JSON-shaped data (objects, arrays, strings, numbers, booleans,
/// null).
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Dump"/> ports PyYAML's representer, serializer, and emitter for that data, so the text is the same byte
/// for byte: block collections (empty ones in flow style), mapping keys in insertion order, an indent of 2, lines
/// folded at 80 columns, non-ASCII text escaped in double quotes (<c>allow_unicode=False</c>), and plain scalars only
/// when YAML 1.1 reads them back as the same type. YamlDotNet's emitter makes different choices (folded block
/// scalars, unescaped Unicode, other quoting rules), so it is not used for writing.
/// </para>
/// <para>
/// <see cref="Load"/> parses with YamlDotNet and types plain scalars with PyYAML's YAML 1.1 rules (<c>yes</c> and
/// <c>on</c> are booleans, <c>0x1F</c> and <c>1_000</c> are ints, <c>1e5</c> is a string). Timestamps, merge keys, and
/// explicit tags other than the standard scalar tags are read as strings.
/// </para>
/// </remarks>
public static class PyYaml
{
    // PyYAML's implicit resolvers (yaml/resolver.py) in registration order, with the first characters each applies to.
    private static readonly (string Tag, Regex Pattern, string FirstCharacters)[] Resolvers =
    [
        ("bool", new Regex("^(?:yes|Yes|YES|no|No|NO|true|True|TRUE|false|False|FALSE|on|On|ON|off|Off|OFF)$", RegexOptions.CultureInvariant), "yYnNtTfFoO"),
        ("float", new Regex(
            @"^(?:[-+]?(?:[0-9][0-9_]*)\.[0-9_]*(?:[eE][-+][0-9]+)?|\.[0-9][0-9_]*(?:[eE][-+][0-9]+)?"
            + @"|[-+]?[0-9][0-9_]*(?::[0-5]?[0-9])+\.[0-9_]*|[-+]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN))$",
            RegexOptions.CultureInvariant), "-+0123456789."),
        ("int", new Regex(
            "^(?:[-+]?0b[0-1_]+|[-+]?0[0-7_]+|[-+]?(?:0|[1-9][0-9_]*)|[-+]?0x[0-9a-fA-F_]+|[-+]?[1-9][0-9_]*(?::[0-5]?[0-9])+)$",
            RegexOptions.CultureInvariant), "-+0123456789"),
        ("merge", new Regex("^(?:<<)$", RegexOptions.CultureInvariant), "<"),
        ("null", new Regex("^(?:~|null|Null|NULL|)$", RegexOptions.CultureInvariant), "~nN"),
        ("timestamp", new Regex(
            "^(?:[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]|[0-9][0-9][0-9][0-9]-[0-9][0-9]?-[0-9][0-9]?(?:[Tt]|[ \t]+)"
            + @"[0-9][0-9]?:[0-9][0-9]:[0-9][0-9](?:\.[0-9]*)?(?:[ \t]*(?:Z|[-+][0-9][0-9]?(?::[0-9][0-9])?))?)$",
            RegexOptions.CultureInvariant), "0123456789"),
        ("value", new Regex("^(?:=)$", RegexOptions.CultureInvariant), "="),
        ("yaml", new Regex(@"^(?:!|&|\*)$", RegexOptions.CultureInvariant), "!&*"),
    ];

    /// <summary>Writes <paramref name="data"/> like <c>yaml.safe_dump(data, sort_keys=False)</c>, ending with <c>\n</c>.</summary>
    /// <exception cref="NotSupportedException">A value is not JSON-shaped.</exception>
    public static string Dump(JsonNode? data) => new Emitter().Dump(Represent(data));

    /// <summary>Reads the first document of <paramref name="yaml"/> like <c>yaml.safe_load(text)</c>; null when there is none.</summary>
    /// <exception cref="YamlException">The text is not valid YAML.</exception>
    public static JsonNode? Load(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        return stream.Documents.Count == 0 ? null : Construct(stream.Documents[0].RootNode);
    }

    /// <summary>
    /// The YAML 1.1 type PyYAML gives a plain scalar with this text (<c>bool</c>, <c>float</c>, <c>int</c>,
    /// <c>null</c>, <c>timestamp</c>, ...), or null when it stays a string.
    /// </summary>
    internal static string? ImplicitTag(string value)
    {
        if (value.Length == 0)
        {
            return "null";
        }

        foreach (var (tag, pattern, firstCharacters) in Resolvers)
        {
            if (firstCharacters.Contains(value[0], StringComparison.Ordinal) && pattern.IsMatch(value))
            {
                return tag;
            }
        }

        return null;
    }

    private static Node Represent(JsonNode? data)
    {
        switch (data)
        {
            case null:
                return TypedScalar("null", "null");
            case JsonObject mapping:
                return new MappingNode([.. mapping.Select(pair => (StringScalar(pair.Key), Represent(pair.Value)))]);
            case JsonArray sequence:
                return new SequenceNode([.. sequence.Select(Represent)]);
            case JsonValue value when value.TryGetValue(out JsonElement element):
                return element.ValueKind switch
                {
                    JsonValueKind.String => StringScalar(element.GetString()!),
                    JsonValueKind.True => TypedScalar("true", "bool"),
                    JsonValueKind.False => TypedScalar("false", "bool"),
                    JsonValueKind.Null => TypedScalar("null", "null"),
                    JsonValueKind.Number => NumberScalar(element.GetRawText()),
                    _ => Represent(JsonNode.Parse(element.GetRawText())),
                };
            case JsonValue value:
                return value.GetValueKind() switch
                {
                    JsonValueKind.String => StringScalar(value.GetValue<string>()),
                    JsonValueKind.True => TypedScalar("true", "bool"),
                    JsonValueKind.False => TypedScalar("false", "bool"),
                    JsonValueKind.Number when value.TryGetValue(out double number) => FloatScalar(number),
                    JsonValueKind.Number when value.TryGetValue(out float number) => FloatScalar(number),
                    JsonValueKind.Number => NumberScalar(value.ToJsonString()),
                    var kind => throw new NotSupportedException($"Cannot write a JSON value of kind {kind} as YAML."),
                };
            default:
                throw new NotSupportedException($"Cannot write {data.GetType().Name} as YAML.");
        }
    }

    // json.loads reads a literal with a fraction or an exponent as a float and anything else as an int.
    private static ScalarNode NumberScalar(string literal) =>
        literal.AsSpan().IndexOfAny('.', 'e', 'E') >= 0
            ? FloatScalar(double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture))
            : TypedScalar(BigInteger.Parse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture), "int");

    // SafeRepresenter.represent_float: repr(data).lower(), plus ".0" before an exponent that has no fraction.
    private static ScalarNode FloatScalar(double value)
    {
        string text;
        if (double.IsNaN(value))
        {
            text = ".nan";
        }
        else if (double.IsInfinity(value))
        {
            text = value > 0 ? ".inf" : "-.inf";
        }
        else
        {
            text = PythonJson.FormatFloat(value).ToLowerInvariant();
            if (!text.Contains('.', StringComparison.Ordinal) && text.Contains('e', StringComparison.Ordinal))
            {
                text = text.Replace("e", ".0e", StringComparison.Ordinal);
            }
        }

        return TypedScalar(text, "float");
    }

    // The serializer marks a scalar implicit when resolving its text gives back its own tag: (plain, quoted).
    private static ScalarNode StringScalar(string value) => new(value, PlainImplicit: ImplicitTag(value) is null, QuotedImplicit: true);

    private static ScalarNode TypedScalar(string text, string tag) => new(text, PlainImplicit: ImplicitTag(text) == tag, QuotedImplicit: false);

    private static JsonNode? Construct(YamlNode node) => node switch
    {
        YamlMappingNode mapping => ConstructMapping(mapping),
        YamlSequenceNode sequence => new JsonArray([.. sequence.Children.Select(Construct)]),
        YamlScalarNode scalar => ConstructScalar(scalar),
        _ => throw new NotSupportedException($"Cannot read the YAML node {node.NodeType}."),
    };

    private static JsonObject ConstructMapping(YamlMappingNode mapping)
    {
        var result = new JsonObject();
        foreach (var (key, value) in mapping.Children)
        {
            var name = Construct(key) switch
            {
                null => "None",
                JsonValue text when text.GetValueKind() == JsonValueKind.String => text.GetValue<string>(),
                var other => other.ToJsonString(),
            };
            result[name] = Construct(value);
        }

        return result;
    }

    private static JsonNode? ConstructScalar(YamlScalarNode scalar)
    {
        var value = scalar.Value ?? "";
        var tag = scalar.Tag.IsEmpty || scalar.Tag.IsNonSpecific
            ? scalar.Style == ScalarStyle.Plain ? ImplicitTag(value) : null
            : scalar.Tag.Value switch
            {
                "tag:yaml.org,2002:bool" => "bool",
                "tag:yaml.org,2002:int" => "int",
                "tag:yaml.org,2002:float" => "float",
                "tag:yaml.org,2002:null" => "null",
                _ => null,
            };
        return tag switch
        {
            "null" => null,
            "bool" => JsonValue.Create(value.ToLowerInvariant() is "yes" or "true" or "on"),
            "int" => JsonNode.Parse(ConstructInt(value).ToString(CultureInfo.InvariantCulture)),
            "float" when ConstructFloat(value) is var number && double.IsFinite(number) => JsonNode.Parse(PythonJson.FormatFloat(number)),
            "float" => JsonValue.Create(ConstructFloat(value)),
            _ => JsonValue.Create(value),
        };
    }

    // SafeConstructor.construct_yaml_int.
    private static BigInteger ConstructInt(string text)
    {
        var value = text.Replace("_", "", StringComparison.Ordinal);
        var sign = value[0] == '-' ? BigInteger.MinusOne : BigInteger.One;
        if (value[0] is '+' or '-')
        {
            value = value[1..];
        }

        if (value == "0")
        {
            return BigInteger.Zero;
        }

        if (value.StartsWith("0b", StringComparison.Ordinal))
        {
            return sign * value[2..].Aggregate(BigInteger.Zero, (total, digit) => (total * 2) + (digit - '0'));
        }

        if (value.StartsWith("0x", StringComparison.Ordinal))
        {
            return sign * BigInteger.Parse("0" + value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }

        if (value[0] == '0')
        {
            return sign * value.Aggregate(BigInteger.Zero, (total, digit) => (total * 8) + (digit - '0'));
        }

        return value.Contains(':', StringComparison.Ordinal)
            ? sign * value.Split(':').Aggregate(BigInteger.Zero, (total, part) => (total * 60) + BigInteger.Parse(part, CultureInfo.InvariantCulture))
            : sign * BigInteger.Parse(value, CultureInfo.InvariantCulture);
    }

    // SafeConstructor.construct_yaml_float.
    private static double ConstructFloat(string text)
    {
        var value = text.Replace("_", "", StringComparison.Ordinal).ToLowerInvariant();
        var sign = value[0] == '-' ? -1.0 : 1.0;
        if (value[0] is '+' or '-')
        {
            value = value[1..];
        }

        return value switch
        {
            ".inf" => sign * double.PositiveInfinity,
            ".nan" => double.NaN,
            _ when value.Contains(':', StringComparison.Ordinal) =>
                sign * value.Split(':').Aggregate(0.0, (total, part) => (total * 60) + double.Parse(part, NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ => sign * double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture),
        };
    }

    private abstract record Node;

    private sealed record ScalarNode(string Value, bool PlainImplicit, bool QuotedImplicit) : Node;

    private sealed record SequenceNode(IReadOnlyList<Node> Items) : Node;

    private sealed record MappingNode(IReadOnlyList<(ScalarNode Key, Node Value)> Pairs) : Node;

    private enum Style
    {
        Plain,
        SingleQuoted,
        DoubleQuoted,
    }

    private sealed record Analysis(int[] Scalar, bool Empty, bool Multiline, bool AllowBlockPlain, bool AllowSingleQuoted);

    /// <summary>
    /// PyYAML's <c>Emitter</c> with <c>allow_unicode=False</c>, <c>indent=2</c>, <c>width=80</c>, and <c>\n</c> line
    /// breaks, for the events <c>safe_dump</c> sends: no anchors, no tags, implicit document markers, and flow style only
    /// for empty collections. Text is handled as Unicode code points, as Python strings are, so columns match.
    /// </summary>
    private sealed class Emitter
    {
        private const int BestIndent = 2;
        private const int BestWidth = 80;

        private readonly StringBuilder output = new();
        private readonly Stack<int?> indents = new();
        private int? indent;
        private bool rootContext;
        private bool mappingContext;
        private bool simpleKeyContext;
        private int column;
        private bool whitespace = true;
        private bool indention = true;
        private bool openEnded;

        public string Dump(Node root)
        {
            ExpectNode(root, root: true);
            WriteIndent();
            if (openEnded)
            {
                WriteIndicator("...", needWhitespace: true);
                WriteIndent();
            }

            return output.ToString();
        }

        private static bool IsBreak(int? ch) => ch is '\n' or 0x85 or 0x2028 or 0x2029;

        private static bool IsWhitespace(int ch) => ch is '\0' or ' ' or '\t' or '\r' || IsBreak(ch);

        private static int[] CodePoints(string text)
        {
            var points = new List<int>(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    points.Add(char.ConvertToUtf32(text[i], text[i + 1]));
                    i++;
                }
                else
                {
                    points.Add(text[i]);
                }
            }

            return [.. points];
        }

        private void ExpectNode(Node node, bool root = false, bool mapping = false, bool simpleKey = false)
        {
            rootContext = root;
            mappingContext = mapping;
            simpleKeyContext = simpleKey;
            switch (node)
            {
                case ScalarNode scalar:
                    WriteScalar(scalar);
                    break;
                case SequenceNode { Items.Count: 0 }:
                    WriteIndicator("[", needWhitespace: true, whitespace: true);
                    WriteIndicator("]", needWhitespace: false);
                    break;
                case SequenceNode sequence:
                    IncreaseIndent(flow: false, indentless: mappingContext && !indention);
                    foreach (var item in sequence.Items)
                    {
                        WriteIndent();
                        WriteIndicator("-", needWhitespace: true, indention: true);
                        ExpectNode(item);
                    }

                    indent = indents.Pop();
                    break;
                case MappingNode { Pairs.Count: 0 }:
                    WriteIndicator("{", needWhitespace: true, whitespace: true);
                    WriteIndicator("}", needWhitespace: false);
                    break;
                case MappingNode mappingNode:
                    IncreaseIndent(flow: false);
                    foreach (var (key, value) in mappingNode.Pairs)
                    {
                        WriteIndent();
                        // Emitter.check_simple_key counts the prepared tag too, and keys are strings: "!!str" is 5 characters.
                        if (Analyze(key.Value) is { Empty: false, Multiline: false } keyAnalysis && keyAnalysis.Scalar.Length + 5 < 128)
                        {
                            ExpectNode(key, mapping: true, simpleKey: true);
                            WriteIndicator(":", needWhitespace: false);
                        }
                        else
                        {
                            WriteIndicator("?", needWhitespace: true, indention: true);
                            ExpectNode(key, mapping: true);
                            WriteIndent();
                            WriteIndicator(":", needWhitespace: true, indention: true);
                        }

                        ExpectNode(value, mapping: true);
                    }

                    indent = indents.Pop();
                    break;
            }
        }

        // Emitter.process_tag, choose_scalar_style, and process_scalar for an event without a requested style.
        private void WriteScalar(ScalarNode scalar)
        {
            var analysis = Analyze(scalar.Value);
            var style = scalar.PlainImplicit && !(simpleKeyContext && (analysis.Empty || analysis.Multiline)) && analysis.AllowBlockPlain
                ? Style.Plain
                : analysis.AllowSingleQuoted && !(simpleKeyContext && analysis.Multiline) ? Style.SingleQuoted : Style.DoubleQuoted;
            if (!(style == Style.Plain ? scalar.PlainImplicit : scalar.QuotedImplicit))
            {
                throw new NotSupportedException($"The scalar '{scalar.Value}' would need an explicit YAML tag.");
            }

            IncreaseIndent(flow: true);
            var split = !simpleKeyContext;
            switch (style)
            {
                case Style.DoubleQuoted:
                    WriteDoubleQuoted(analysis.Scalar, split);
                    break;
                case Style.SingleQuoted:
                    WriteSingleQuoted(analysis.Scalar, split);
                    break;
                default:
                    WritePlain(analysis.Scalar, split);
                    break;
            }

            indent = indents.Pop();
        }

        private void IncreaseIndent(bool flow, bool indentless = false)
        {
            indents.Push(indent);
            if (indent is null)
            {
                indent = flow ? BestIndent : 0;
            }
            else if (!indentless)
            {
                indent += BestIndent;
            }
        }

        // Emitter.analyze_scalar with allow_unicode=False: everything outside printable ASCII and \n is special.
        private static Analysis Analyze(string value)
        {
            var scalar = CodePoints(value);
            if (scalar.Length == 0)
            {
                return new Analysis(scalar, Empty: true, Multiline: false, AllowBlockPlain: true, AllowSingleQuoted: true);
            }

            var documentIndicator = value.StartsWith("---", StringComparison.Ordinal) || value.StartsWith("...", StringComparison.Ordinal);
            var blockIndicators = documentIndicator;
            var lineBreaks = false;
            var specialCharacters = false;
            var leadingOrTrailing = false;
            var breakSpace = false;
            var spaceBreak = false;
            var precededByWhitespace = true;
            var followedByWhitespace = scalar.Length == 1 || IsWhitespace(scalar[1]);
            var previousSpace = false;
            var previousBreak = false;
            for (var index = 0; index < scalar.Length; index++)
            {
                var ch = scalar[index];
                if (index == 0)
                {
                    blockIndicators |= ch < 0x80 && "#,[]{}&*!|>'\"%@`".Contains((char)ch, StringComparison.Ordinal);
                    blockIndicators |= ch is '?' or ':' or '-' && followedByWhitespace;
                }
                else
                {
                    blockIndicators |= ch == ':' && followedByWhitespace;
                    blockIndicators |= ch == '#' && precededByWhitespace;
                }

                lineBreaks |= IsBreak(ch);
                specialCharacters |= !(ch == '\n' || ch is >= 0x20 and <= 0x7E);
                if (ch == ' ')
                {
                    leadingOrTrailing |= index == 0 || index == scalar.Length - 1;
                    breakSpace |= previousBreak;
                    previousSpace = true;
                    previousBreak = false;
                }
                else if (IsBreak(ch))
                {
                    leadingOrTrailing |= index == 0 || index == scalar.Length - 1;
                    spaceBreak |= previousSpace;
                    previousSpace = false;
                    previousBreak = true;
                }
                else
                {
                    previousSpace = false;
                    previousBreak = false;
                }

                precededByWhitespace = IsWhitespace(ch);
                followedByWhitespace = index + 2 >= scalar.Length || IsWhitespace(scalar[index + 2]);
            }

            var allowBlockPlain = !(leadingOrTrailing || breakSpace || spaceBreak || specialCharacters || lineBreaks || blockIndicators);
            var allowSingleQuoted = !(breakSpace || spaceBreak || specialCharacters);
            return new Analysis(scalar, Empty: false, lineBreaks, allowBlockPlain, allowSingleQuoted);
        }

        private void WriteIndicator(string indicator, bool needWhitespace, bool whitespace = false, bool indention = false)
        {
            var data = this.whitespace || !needWhitespace ? indicator : " " + indicator;
            this.whitespace = whitespace;
            this.indention = this.indention && indention;
            column += data.Length;
            openEnded = false;
            output.Append(data);
        }

        private void WriteIndent()
        {
            var target = indent ?? 0;
            if (!indention || column > target || (column == target && !whitespace))
            {
                WriteLineBreak();
            }

            if (column < target)
            {
                whitespace = true;
                output.Append(' ', target - column);
                column = target;
            }
        }

        private void WriteLineBreak(int? data = null)
        {
            whitespace = true;
            indention = true;
            column = 0;
            output.Append(data is { } character ? char.ConvertFromUtf32(character) : "\n");
        }

        private void WriteText(int[] text, int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                output.Append(char.ConvertFromUtf32(text[i]));
            }

            column += Math.Max(0, end - start);
        }

        private void WriteBreaks(int[] text, int start, int end)
        {
            if (text[start] == '\n')
            {
                WriteLineBreak();
            }

            for (var i = start; i < end; i++)
            {
                WriteLineBreak(text[i] == '\n' ? null : text[i]);
            }
        }

        private void WriteSingleQuoted(int[] text, bool split)
        {
            WriteIndicator("'", needWhitespace: true);
            var spaces = false;
            var breaks = false;
            var start = 0;
            for (var end = 0; end <= text.Length; end++)
            {
                int? ch = end < text.Length ? text[end] : null;
                if (spaces)
                {
                    if (ch != ' ')
                    {
                        if (start + 1 == end && column > BestWidth && split && start != 0 && end != text.Length)
                        {
                            WriteIndent();
                        }
                        else
                        {
                            WriteText(text, start, end);
                        }

                        start = end;
                    }
                }
                else if (breaks)
                {
                    if (!IsBreak(ch))
                    {
                        WriteBreaks(text, start, end);
                        WriteIndent();
                        start = end;
                    }
                }
                else if ((ch is null or ' ' or '\'' || IsBreak(ch)) && start < end)
                {
                    WriteText(text, start, end);
                    start = end;
                }

                if (ch == '\'')
                {
                    output.Append("''");
                    column += 2;
                    start = end + 1;
                }

                if (ch is { } current)
                {
                    spaces = current == ' ';
                    breaks = IsBreak(current);
                }
            }

            WriteIndicator("'", needWhitespace: false);
        }

        private void WriteDoubleQuoted(int[] text, bool split)
        {
            WriteIndicator("\"", needWhitespace: true);
            var start = 0;
            for (var end = 0; end <= text.Length; end++)
            {
                int? ch = end < text.Length ? text[end] : null;
                if (ch is null or '"' or '\\' or 0x85 or 0x2028 or 0x2029 or 0xFEFF or not (>= 0x20 and <= 0x7E))
                {
                    if (start < end)
                    {
                        WriteText(text, start, end);
                        start = end;
                    }

                    if (ch is { } special)
                    {
                        var escape = Escape(special);
                        output.Append(escape);
                        column += escape.Length;
                        start = end + 1;
                    }
                }

                // A line may also end right after an escape sequence (start >= end), as in PyYAML (libyaml folds only at spaces).
                if (end > 0 && end < text.Length - 1 && (ch == ' ' || start >= end) && column + (end - start) > BestWidth && split)
                {
                    if (start < end)
                    {
                        WriteText(text, start, end);
                        start = end;
                    }

                    output.Append('\\');
                    column++;
                    WriteIndent();
                    whitespace = false;
                    indention = false;
                    if (text[start] == ' ')
                    {
                        output.Append('\\');
                        column++;
                    }
                }
            }

            WriteIndicator("\"", needWhitespace: false);
        }

        private static string Escape(int ch) => ch switch
        {
            '\0' => "\\0",
            '\a' => "\\a",
            '\b' => "\\b",
            '\t' => "\\t",
            '\n' => "\\n",
            '\v' => "\\v",
            '\f' => "\\f",
            '\r' => "\\r",
            0x1B => "\\e",
            '"' => "\\\"",
            '\\' => "\\\\",
            0x85 => "\\N",
            0xA0 => "\\_",
            0x2028 => "\\L",
            0x2029 => "\\P",
            <= 0xFF => "\\x" + ch.ToString("X2", CultureInfo.InvariantCulture),
            <= 0xFFFF => "\\u" + ch.ToString("X4", CultureInfo.InvariantCulture),
            _ => "\\U" + ch.ToString("X8", CultureInfo.InvariantCulture),
        };

        private void WritePlain(int[] text, bool split)
        {
            if (rootContext)
            {
                openEnded = true;
            }

            if (text.Length == 0)
            {
                return;
            }

            if (!whitespace)
            {
                output.Append(' ');
                column++;
            }

            whitespace = false;
            indention = false;
            var spaces = false;
            var start = 0;
            for (var end = 0; end <= text.Length; end++)
            {
                int? ch = end < text.Length ? text[end] : null;
                if (spaces)
                {
                    if (ch != ' ')
                    {
                        if (start + 1 == end && column > BestWidth && split)
                        {
                            WriteIndent();
                            whitespace = false;
                            indention = false;
                        }
                        else
                        {
                            WriteText(text, start, end);
                        }

                        start = end;
                    }
                }
                else if (ch is null or ' ')
                {
                    // Plain scalars never hold line breaks: Analyze disallows the plain style for them.
                    WriteText(text, start, end);
                    start = end;
                }

                spaces = ch == ' ';
            }
        }
    }
}
