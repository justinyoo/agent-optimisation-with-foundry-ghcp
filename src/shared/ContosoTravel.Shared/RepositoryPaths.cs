namespace ContosoTravel.Shared;

/// <summary>Finds the repository root: the folder that holds <c>ContosoTravel.slnx</c>.</summary>
/// <remarks>For tests and local runs. Deployed apps get their files from configured paths instead.</remarks>
public static class RepositoryPaths
{
    /// <summary>The file that marks the repository root.</summary>
    public const string SolutionFileName = "ContosoTravel.slnx";

    /// <summary>
    /// Walks up from <paramref name="start"/> to the folder that holds <see cref="SolutionFileName"/>. Without a start,
    /// tries <see cref="AppContext.BaseDirectory"/>, then the folder of a file-based app's <c>.cs</c> file, then the
    /// current directory.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">No folder above the start holds the solution file.</exception>
    public static string FindRoot(string? start = null) =>
        TryFindRoot(start) ?? throw new DirectoryNotFoundException(
            $"Could not find {SolutionFileName} in {string.Join(", ", Starts(start))} or any folder above. Run this from inside the repository.");

    /// <summary>Like <see cref="FindRoot"/>, but returns null when no folder holds the solution file.</summary>
    public static string? TryFindRoot(string? start = null)
    {
        foreach (var candidate in Starts(start))
        {
            for (var folder = new DirectoryInfo(candidate); folder is not null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, SolutionFileName)))
                {
                    return Path.TrimEndingDirectorySeparator(folder.FullName);
                }
            }
        }

        return null;
    }

    private static IEnumerable<string> Starts(string? start)
    {
        IEnumerable<string?> candidates = start is not null
            ? [start]
            : [AppContext.BaseDirectory, AppContext.GetData("EntryPointFileDirectoryPath") as string, Environment.CurrentDirectory];
        return candidates
            .Where(candidate => !string.IsNullOrEmpty(candidate))
            .Select(candidate => Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate!)))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }
}
