// Tool version checks for the file-based apps in src/scripts: `#:include _lib/ToolVersions.cs`.
using System.Globalization;
using System.Text.RegularExpressions;

namespace ContosoTravel.Scripts;

/// <summary>
/// A <c>major.minor.patch[-prerelease]</c> version, ordered by SemVer 2.0 precedence: a prerelease comes before its
/// release, and prerelease identifiers compare numerically when both are numbers, otherwise as ordinal text.
/// </summary>
public sealed partial record SemanticVersion(int Major, int Minor, int Patch, string? Prerelease) : IComparable<SemanticVersion>
{
    /// <summary>
    /// Reads the first version in <paramref name="text"/>: <c>1.40.0</c>, <c>0.0.17-preview</c>, <c>v2.93.0</c>, or the
    /// version inside <c>PowerShell 7.7.0</c>. A missing patch reads as 0, and build metadata (<c>+abc</c>) is ignored.
    /// </summary>
    /// <returns>The version, or null when the text holds none.</returns>
    public static SemanticVersion? TryParse(string? text)
    {
        if (text is null || VersionPattern().Match(text) is not { Success: true } match)
        {
            return null;
        }

        static int Number(Group group) => group.Success ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 0;
        return new SemanticVersion(
            Number(match.Groups["major"]),
            Number(match.Groups["minor"]),
            Number(match.Groups["patch"]),
            match.Groups["pre"].Success ? match.Groups["pre"].Value : null);
    }

    /// <inheritdoc/>
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var core = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (core != 0 || Prerelease == other.Prerelease)
        {
            return core;
        }

        if (Prerelease is null || other.Prerelease is null)
        {
            return Prerelease is null ? 1 : -1;
        }

        var mine = Prerelease.Split('.');
        var theirs = other.Prerelease.Split('.');
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
        {
            var mineIsNumber = int.TryParse(mine[i], NumberStyles.None, CultureInfo.InvariantCulture, out var mineNumber);
            var theirsIsNumber = int.TryParse(theirs[i], NumberStyles.None, CultureInfo.InvariantCulture, out var theirsNumber);
            var order = (mineIsNumber, theirsIsNumber) switch
            {
                (true, true) => mineNumber.CompareTo(theirsNumber),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(mine[i], theirs[i]),
            };
            if (order != 0)
            {
                return order;
            }
        }

        return mine.Length.CompareTo(theirs.Length);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Prerelease is null ? "" : "-" + Prerelease);

    [GeneratedRegex(@"(?<![0-9.])v?(?<major>[0-9]+)\.(?<minor>[0-9]+)(?:\.(?<patch>[0-9]+))?(?:-(?<pre>[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}

/// <summary>Version requirements as <c>azure.yaml</c> writes them under <c>requiredVersions</c>, for example <c>&gt;= 1.40.0</c>.</summary>
public static partial class VersionRequirement
{
    /// <summary>
    /// Whether <paramref name="version"/> meets <paramref name="requirement"/>: comparisons (<c>&gt;=</c>, <c>&gt;</c>,
    /// <c>&lt;=</c>, <c>&lt;</c>, <c>=</c>, <c>==</c>, <c>!=</c>; none means <c>=</c>) that must all hold, separated by
    /// spaces or commas, with <c>||</c> between alternatives.
    /// </summary>
    /// <returns>The answer, or null when the requirement cannot be read.</returns>
    public static bool? IsMetBy(string requirement, SemanticVersion version)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentNullException.ThrowIfNull(version);
        bool? answer = null;
        foreach (var alternative in requirement.Split("||"))
        {
            var clauses = ClausePattern().Matches(alternative);
            if (clauses.Count == 0 || ClausePattern().Replace(alternative, "").Trim(' ', ',', '\t') is { Length: > 0 })
            {
                return null;
            }

            var met = true;
            foreach (Match clause in clauses)
            {
                var order = version.CompareTo(SemanticVersion.TryParse(clause.Groups["version"].Value));
                met &= clause.Groups["op"].Value switch
                {
                    ">=" => order >= 0,
                    ">" => order > 0,
                    "<=" => order <= 0,
                    "<" => order < 0,
                    "!=" => order != 0,
                    _ => order == 0,
                };
            }

            answer = (answer ?? false) || met;
        }

        return answer;
    }

    [GeneratedRegex(@"(?<op>>=|<=|!=|==|=|>|<)?\s*(?<version>v?[0-9]+\.[0-9]+(?:\.[0-9]+)?(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex ClausePattern();
}
