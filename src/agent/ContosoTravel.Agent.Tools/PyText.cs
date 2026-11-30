namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Python <c>str</c> operations the tools rely on, with Python's exact semantics where .NET differs.
/// </summary>
internal static class PyText
{
    public static IComparer<string> CodePointOrder { get; } = Comparer<string>.Create(Compare);

    /// <summary><c>str.strip()</c>: Python also treats U+001C..U+001F as whitespace.</summary>
    public static string Strip(string value)
    {
        var start = 0;
        var end = value.Length;
        while (start < end && IsSpace(value[start]))
        {
            start++;
        }

        while (end > start && IsSpace(value[end - 1]))
        {
            end--;
        }

        return value[start..end];
    }

    /// <summary><c>str.upper()</c> for the ASCII codes and names the fixtures use.</summary>
    /// <remarks>Python's full case mapping also expands characters such as ß to SS; no fixture code can be produced that way.</remarks>
    public static string Upper(string value) => value.ToUpperInvariant();

    /// <summary><c>str.lower()</c>, including Python's full mapping of U+0130 to "i" plus a combining dot.</summary>
    public static string Lower(string value) =>
        (value.Contains('\u0130', StringComparison.Ordinal) ? value.Replace("\u0130", "i\u0307", StringComparison.Ordinal) : value)
            .ToLowerInvariant();

    /// <summary>Python string comparison: by Unicode code point, not UTF-16 code unit.</summary>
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

    /// <summary><c>PurePosixPath(path).stem</c> — the hosted agent runs on Linux.</summary>
    public static string PosixStem(string path)
    {
        var name = "";
        foreach (var part in path.Split('/'))
        {
            if (part.Length > 0 && part != ".")
            {
                name = part;
            }
        }

        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[..dot] : name;
    }

    private static bool IsSpace(char c) => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f';

    private static int NextCodePoint(string text, ref int index)
    {
        var c = text[index++];
        if (char.IsHighSurrogate(c) && index < text.Length && char.IsLowSurrogate(text[index]))
        {
            return char.ConvertToUtf32(c, text[index++]);
        }

        return c;
    }
}
