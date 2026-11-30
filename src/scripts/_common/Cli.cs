// Runs external CLIs (azd, az, git, dotnet) for the file-based apps in src/scripts and src/training:
// `#:include _common/Cli.cs` next to ConsoleOutput.cs, plus the ContosoTravel.Shared `#:project` directive.
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Shared;
using Microsoft.Win32.SafeHandles;

namespace ContosoTravel.Scripts;

/// <summary>Options for <see cref="Cli.RunAsync"/>.</summary>
public sealed record CliOptions
{
    /// <summary>Folder to run in; the current directory when null.</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>Extra environment variables for the command; a null value removes an inherited variable.</summary>
    public IReadOnlyDictionary<string, string?>? Environment { get; init; }

    /// <summary>Stops the command, and every process it started, after this long; null waits indefinitely.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Passes the command's stderr straight through to this app's stderr (live progress); <see cref="CliResult.StdErr"/> stays empty.</summary>
    public bool StreamStdErr { get; init; }
}

/// <summary>The outcome of one command. <see cref="Command"/> names only the program and its subcommand words, so it is safe to log.</summary>
public sealed record CliResult(string Command, int ExitCode, string StdOut, string StdErr, bool TimedOut, TimeSpan Elapsed)
{
    /// <summary>True when the command exited with code 0 before the timeout.</summary>
    public bool Succeeded => ExitCode == 0 && !TimedOut;

    /// <summary>Returns this result, or throws a <see cref="ScriptException"/> carrying <see cref="FailureMessage"/>.</summary>
    public CliResult EnsureSuccess() => Succeeded ? this : throw new ScriptException(FailureMessage());

    /// <summary>Checks <see cref="EnsureSuccess"/>, then parses stdout as JSON.</summary>
    /// <exception cref="ScriptException">The command failed or stdout is not JSON.</exception>
    public JsonNode ParseJson()
    {
        EnsureSuccess();
        try
        {
            return JsonNode.Parse(StdOut) ?? throw new JsonException("The output is the JSON literal null.");
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"{Command} did not print valid JSON: {ex.Message}");
        }
    }

    /// <summary>Checks <see cref="EnsureSuccess"/>, then reads stdout as <typeparamref name="T"/> with <see cref="ContosoJson.Options"/>.</summary>
    /// <exception cref="ScriptException">The command failed or stdout does not match <typeparamref name="T"/>.</exception>
    public T ParseJson<T>()
    {
        EnsureSuccess();
        try
        {
            return (T)(JsonSerializer.Deserialize(StdOut, ContosoJson.Options.GetTypeInfo(typeof(T)))
                ?? throw new JsonException("The output is the JSON literal null."));
        }
        catch (JsonException ex)
        {
            throw new ScriptException($"{Command} did not print JSON for {typeof(T).Name}: {ex.Message}");
        }
    }

    /// <summary>One line for logs: the command, how it ended, and the last 600 characters of its error output.</summary>
    public string FailureMessage()
    {
        if (TimedOut)
        {
            return $"{Command} timed out after {Elapsed.TotalSeconds:0} seconds.";
        }

        var output = string.Join(" ", (string.IsNullOrWhiteSpace(StdErr) ? StdOut : StdErr)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Readable)
            .Where(line => line.Length > 0));
        if (output.Length > 600)
        {
            output = "..." + output[^600..];
        }

        return output.Length == 0 ? $"{Command} exited with code {ExitCode}." : $"{Command} exited with code {ExitCode}: {output}";
    }

    // azd wraps its messages in JSON when it detects automation or an AI agent; keep only the text.
    private static string Readable(string line)
    {
        if (line.StartsWith('{') && ParseObject(line) is { } json && (Text(json["error"]) ?? Text((json["data"] as JsonObject)?["message"])) is { } text)
        {
            line = Text(json["suggestion"]) is { } suggestion ? $"{text.TrimEnd('.')}. {suggestion}" : text;
        }

        return line.StartsWith("ERROR: ", StringComparison.Ordinal) ? line["ERROR: ".Length..] : line;
    }

    private static JsonObject? ParseObject(string line)
    {
        try
        {
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && text.Trim() is { Length: > 0 } trimmed ? trimmed : null;
}

/// <summary>The program is not on PATH. Exit code 4, like the "Missing command" check in the session shell scripts.</summary>
public sealed class CommandNotFoundException(string command)
    : ScriptException($"Command '{command}' was not found on PATH. Install it (or open the dev container) and try again.", exitCode: 4)
{
    /// <summary>The program name that could not be found.</summary>
    public string Command { get; } = command;
}

/// <summary>Runs command-line tools and captures their output as UTF-8 text.</summary>
/// <remarks>
/// <para>Programs are looked up on PATH before they start. On Windows the lookup also tries the PATHEXT extensions,
/// which <see cref="ProcessStartInfo"/> does not do, so <c>az</c> resolves to <c>az.cmd</c>. Batch files run through
/// cmd.exe with every argument quoted, so <c>&amp;</c>, <c>|</c>, <c>%</c>, and parentheses reach the tool unchanged.</para>
/// <para>Commands get an empty stdin, so a tool that unexpectedly prompts fails instead of waiting for input.</para>
/// </remarks>
public static class Cli
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] LaunchableExtensions = [".com", ".exe", ".bat", ".cmd"];

    /// <summary>Blocking form of <see cref="RunAsync"/> for startup code.</summary>
    public static CliResult Run(string command, IEnumerable<string> arguments, CliOptions? options = null) =>
        RunAsync(command, arguments, options).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="command"/> and returns its exit code and output. A non-zero exit code does not throw; see <see cref="CliResult.EnsureSuccess"/>.</summary>
    /// <exception cref="CommandNotFoundException">The program is not on PATH.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled; the command and its child processes were stopped.</exception>
    public static async Task<CliResult> RunAsync(string command, IEnumerable<string> arguments, CliOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(arguments);
        options ??= new CliOptions();
        var argumentList = arguments.ToList();
        var label = string.Join(' ', argumentList.TakeWhile(IsSubcommand).Take(3).Prepend(Path.GetFileNameWithoutExtension(command)));
        var executable = Resolve(command) ?? throw new CommandNotFoundException(command);
        if (options.WorkingDirectory is { } folder && !Directory.Exists(folder))
        {
            throw new DirectoryNotFoundException($"Cannot run {label}: the folder {folder} does not exist.");
        }

        using var standardInput = File.OpenNullHandle();
        cancellationToken.ThrowIfCancellationRequested();
        var startInfo = CreateStartInfo(executable, argumentList, options, standardInput);
        var stopwatch = Stopwatch.StartNew();
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start {label}.");
        using var timeout = new CancellationTokenSource(options.Timeout ?? Timeout.InfiniteTimeSpan);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var (stdout, stderr) = options.StreamStdErr
                ? (await process.StandardOutput.ReadToEndAsync(linked.Token).ConfigureAwait(false), "")
                : await process.ReadAllTextAsync(linked.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            return new CliResult(label, process.ExitCode, stdout, stderr, TimedOut: false, stopwatch.Elapsed);
        }
        catch (OperationCanceledException)
        {
            // Process.RunAndCaptureTextAsync stops only the direct child, which would leave az's python.exe or
            // azd's extension processes running after a timeout, so stop the whole tree here.
            StopTree(process);
            cancellationToken.ThrowIfCancellationRequested();
            return new CliResult(label, -1, "", "", TimedOut: true, stopwatch.Elapsed);
        }
    }

    /// <summary>Finds <paramref name="command"/> on PATH, trying the PATHEXT extensions on Windows. Returns the full path, or null.</summary>
    public static string? Resolve(string command) =>
        Resolve(command, Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATHEXT"));

    internal static string? Resolve(string command, string? searchPath, string? pathExtensions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        string[] extensions = OperatingSystem.IsWindows()
            ? [.. (pathExtensions ?? ".COM;.EXE;.BAT;.CMD")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(extension => extension.ToLowerInvariant())
                .Where(extension => LaunchableExtensions.Contains(extension))]
            : [];
        if (command.Contains(Path.DirectorySeparatorChar) || command.Contains(Path.AltDirectorySeparatorChar))
        {
            return Candidates(Path.GetFullPath(command), extensions).FirstOrDefault(IsExecutable);
        }

        foreach (var folder in (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Candidates(Path.Combine(folder.Trim('"'), command), extensions).FirstOrDefault(IsExecutable) is { } match)
            {
                return Path.GetFullPath(match);
            }
        }

        return null;
    }

    // A name that already ends in a launchable extension is used as-is; otherwise each PATHEXT extension is tried in order.
    private static IEnumerable<string> Candidates(string path, string[] extensions) =>
        extensions.Length == 0 || extensions.Contains(Path.GetExtension(path).ToLowerInvariant())
            ? [path]
            : extensions.Select(extension => path + extension);

    private static bool IsExecutable(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        if (OperatingSystem.IsWindows())
        {
            return true;
        }

        return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
    }

    private static bool IsSubcommand(string argument) =>
        argument.Length > 0 && char.IsAsciiLetterLower(argument[0]) && argument.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static ProcessStartInfo CreateStartInfo(string executable, List<string> arguments, CliOptions options, SafeFileHandle standardInput)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            WorkingDirectory = options.WorkingDirectory ?? "",
            StandardInputHandle = standardInput,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Utf8,
            RedirectStandardError = !options.StreamStdErr,
        };
        if (!options.StreamStdErr)
        {
            startInfo.StandardErrorEncoding = Utf8;
        }

        foreach (var (name, value) in options.Environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                startInfo.Environment.Remove(name);
            }
            else
            {
                startInfo.Environment[name] = value;
            }
        }

        if (OperatingSystem.IsWindows() && (executable.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || executable.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
        {
            startInfo.FileName = Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } shell ? shell : Path.Combine(Environment.SystemDirectory, "cmd.exe");
            startInfo.Arguments = BatchArguments(executable, arguments, startInfo.Environment);
        }
        else
        {
            arguments.ForEach(startInfo.ArgumentList.Add);
        }

        return startInfo;
    }

    // cmd.exe parses a batch file's command line twice: once for /c and again where the batch file expands %*.
    // Unquoted & | < > ( ) ^ would split or redirect the command, so every argument is quoted. The values travel in
    // environment variables because cmd.exe does not expand %VAR% again inside text that came from an expansion.
    private static string BatchArguments(string batchFile, List<string> arguments, IDictionary<string, string?> environment)
    {
        var line = new StringBuilder("/d /s /v:off /c \"\"").Append(batchFile).Append('"');
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            if (argument.AsSpan().IndexOfAny('"', '\r', '\n') >= 0)
            {
                throw new ArgumentException(
                    $"cmd.exe cannot pass double quotes or line breaks to {Path.GetFileName(batchFile)} safely. Pass the value in a file instead (for example az ... --body @request.json).",
                    nameof(arguments));
            }

            if (argument.Length == 0)
            {
                line.Append(" \"\"");
                continue;
            }

            // Programs read \" as an escaped quote, so trailing backslashes are doubled before the closing quote.
            var trailingBackslashes = argument.Length - argument.TrimEnd('\\').Length;
            environment[$"CONTOSO_CLI_ARG{i}"] = argument + new string('\\', trailingBackslashes);
            line.Append($" \"%CONTOSO_CLI_ARG{i}%\"");
        }

        return line.Append('"').ToString();
    }

    private static void StopTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or AggregateException or NotSupportedException)
        {
            // The process exited on its own or could not be stopped; either way the caller gets a timed-out result.
        }
    }
}
