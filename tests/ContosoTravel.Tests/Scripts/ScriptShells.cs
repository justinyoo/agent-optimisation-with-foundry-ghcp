namespace ContosoTravel.Tests.Scripts;

/// <summary>The shells that the script tests run the session scripts with.</summary>
internal static class ScriptShells
{
    /// <summary>
    /// /bin/bash outside Windows (bash 3.2 on macOS, the oldest the scripts support), and Git Bash on Windows, picked
    /// like scripts/01-validate.ps1 does. A bare "bash" on Windows starts the WSL launcher in System32 before anything
    /// on PATH; it runs Linux instead, or fails when no distribution is installed, as on GitHub's Windows runners.
    /// </summary>
    public static string Bash { get; } = FindBash();

    /// <summary>The executable for a shell the tests name: <c>bash</c> or <c>pwsh</c>.</summary>
    public static string Executable(string shell) => shell == "bash" ? Bash : shell;

    private static string FindBash()
    {
        if (!OperatingSystem.IsWindows())
            return "/bin/bash";
        var gitBash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "bin", "bash.exe");
        if (File.Exists(gitBash))
            return gitBash;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder.Trim('"'), "bash.exe");
            if (File.Exists(candidate)
                && !candidate.Contains(@"\System32\", StringComparison.OrdinalIgnoreCase)
                && !candidate.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
                return candidate;
        }
        return "bash";
    }
}
