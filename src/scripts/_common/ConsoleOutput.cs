// Output contract for every file-based app in src/scripts and src/training: `#:include _common/ConsoleOutput.cs`
// (from src/training: `../scripts/_common/ConsoleOutput.cs`) plus the ContosoTravel.Shared `#:project` directive.
using System.Globalization;
using System.Text;
using System.Text.Json;
using ContosoTravel.Shared;

namespace ContosoTravel.Scripts;

/// <summary>
/// The output contract: a machine-readable result goes to stdout as exactly one compact JSON line, and everything
/// meant for people (progress, warnings, errors, tables) goes to stderr.
/// </summary>
/// <remarks>Using this class switches stdout and stderr to UTF-8 without a byte order mark.</remarks>
public static class ConsoleOutput
{
    private static int resultWritten;

    static ConsoleOutput()
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (Console.OutputEncoding.CodePage == utf8.CodePage)
        {
            return;
        }

        try
        {
            Console.OutputEncoding = utf8;
        }
        catch (IOException)
        {
            // No console is attached, so write UTF-8 to the redirected handles directly.
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
        }
    }

    /// <summary>Runs the app body and turns failures into exit codes: <c>return await ConsoleOutput.RunAsync(async ct =&gt; { ... });</c></summary>
    /// <remarks>
    /// A <see cref="ScriptException"/> prints its message without a stack trace and returns its exit code. The first
    /// Ctrl+C cancels the token passed to <paramref name="main"/> and returns 130; a second Ctrl+C ends the process.
    /// Any other exception prints in full and returns 1.
    /// </remarks>
    public static async Task<int> RunAsync(Func<CancellationToken, Task<int>> main)
    {
        ArgumentNullException.ThrowIfNull(main);
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = !cancellation.IsCancellationRequested;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            return await main(cancellation.Token).ConfigureAwait(false);
        }
        catch (ScriptException ex)
        {
            Error(ex.Message);
            return ex.ExitCode;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Error("Cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            Error(ex.ToString());
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    /// <summary>Writes the machine-readable result as one compact JSON line on stdout. Call it at most once.</summary>
    /// <remarks>The line ends with <c>\n</c> on every OS, so bash command substitution keeps no stray <c>\r</c>.</remarks>
    public static void Result(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var line = JsonSerializer.Serialize(value, ContosoJson.Options.GetTypeInfo(value.GetType()));
        if (Interlocked.Exchange(ref resultWritten, 1) == 1)
        {
            throw new InvalidOperationException("The result line was already written; stdout carries exactly one JSON line.");
        }

        Console.Out.Write(line + "\n");
        Console.Out.Flush();
    }

    /// <summary>Writes progress for people to stderr.</summary>
    public static void Info(string message) => Console.Error.WriteLine(message);

    /// <summary>Writes a warning to stderr.</summary>
    public static void Warn(string message) => Console.Error.WriteLine($"Warning: {message}");

    /// <summary>Writes an error to stderr.</summary>
    public static void Error(string message) => Console.Error.WriteLine($"Error: {message}");
}

/// <summary>
/// An expected failure, like Python's <c>SystemExit("message")</c>: <see cref="ConsoleOutput.RunAsync"/> prints the
/// message without a stack trace and exits with <see cref="ExitCode"/>.
/// </summary>
public class ScriptException(string message, int exitCode = 1) : Exception(message)
{
    /// <summary>The process exit code to return.</summary>
    public int ExitCode { get; } = exitCode;
}

/// <summary>Column alignment in a Markdown table.</summary>
public enum ColumnAlign
{
    /// <summary>Written as <c>---</c>.</summary>
    Left,

    /// <summary>Written as <c>---:</c>.</summary>
    Right,

    /// <summary>Written as <c>:---:</c>.</summary>
    Center,
}

/// <summary>Renders Markdown tables in the format the Python scripts printed.</summary>
public static class MarkdownTable
{
    /// <summary>Renders a header row, an alignment row, and the data rows, joined with <c>\n</c> (no trailing newline).</summary>
    /// <param name="headers">Column titles.</param>
    /// <param name="rows">Cells per row; null cells and missing trailing cells render empty.</param>
    /// <param name="alignments">One alignment per column; every column is <see cref="ColumnAlign.Left"/> when omitted.</param>
    /// <param name="padded">
    /// False (the default) writes <c>| a | b |</c> rows under a <c>|---|---:|</c> alignment row, the same text the
    /// Python scripts wrote. True pads every column to one width so the table also lines up in a terminal.
    /// </param>
    /// <remarks>Pipes in cells are escaped as <c>\|</c>, and line breaks become spaces.</remarks>
    public static string Render(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, IReadOnlyList<ColumnAlign>? alignments = null, bool padded = false)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);
        if (headers.Count == 0)
        {
            throw new ArgumentException("A table needs at least one column.", nameof(headers));
        }

        if (alignments is not null && alignments.Count != headers.Count)
        {
            throw new ArgumentException($"Give one alignment per column ({headers.Count}).", nameof(alignments));
        }

        var table = new List<string[]> { headers.Select(Cell).ToArray() };
        foreach (var row in rows)
        {
            if (row.Count > headers.Count)
            {
                throw new ArgumentException($"A row has {row.Count} cells but the table has {headers.Count} columns.", nameof(rows));
            }

            table.Add([.. Enumerable.Range(0, headers.Count).Select(i => Cell(i < row.Count ? row[i] : null))]);
        }

        var align = Enumerable.Range(0, headers.Count).Select(i => alignments?[i] ?? ColumnAlign.Left).ToArray();
        var widths = Enumerable.Range(0, headers.Count).Select(i => padded ? Math.Max(3, table.Max(row => Width(row[i]))) : 0).ToArray();
        var lines = table.Select(row => "| " + string.Join(" | ", row.Select((cell, i) => padded ? Pad(cell, widths[i], align[i]) : cell)) + " |").ToList();
        lines.Insert(1, "|" + string.Join("|", align.Select((a, i) => Rule(a, padded ? widths[i] + 2 : 0))) + "|");
        return string.Join("\n", lines);
    }

    private static string Cell(string? text) =>
        text is null ? "" : text.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");

    // `width` spans the whole cell including its two spaces; 0 gives the fixed `---` form of the Python scripts.
    private static string Rule(ColumnAlign align, int width)
    {
        var colons = align switch { ColumnAlign.Right => 1, ColumnAlign.Center => 2, _ => 0 };
        var dashes = new string('-', width == 0 ? 3 : width - colons);
        return align switch { ColumnAlign.Right => dashes + ":", ColumnAlign.Center => ":" + dashes + ":", _ => dashes };
    }

    private static string Pad(string cell, int width, ColumnAlign align)
    {
        var space = width - Width(cell);
        return align switch
        {
            ColumnAlign.Right => new string(' ', space) + cell,
            ColumnAlign.Center => new string(' ', space / 2) + cell + new string(' ', space - (space / 2)),
            _ => cell + new string(' ', space),
        };
    }

    // Terminal columns: East Asian wide characters (Hangul, CJK, emoji) take two, combining marks take none.
    private static int Width(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
            {
                continue;
            }

            width += rune.Value is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xAC00 and <= 0xD7A3)
                or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFF60)
                or (>= 0xFFE0 and <= 0xFFE6) or (>= 0x1F300 and <= 0x1FAFF) or (>= 0x20000 and <= 0x3FFFD) ? 2 : 1;
        }

        return width;
    }
}
