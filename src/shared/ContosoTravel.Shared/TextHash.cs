using System.Security.Cryptography;
using System.Text;

namespace ContosoTravel.Shared;

/// <summary>
/// SHA-256 hashes of text files that agree across operating systems: every CRLF is hashed as LF, so a Windows checkout
/// (core.autocrlf) and a Linux checkout give the same value, and on a file with LF endings the value equals
/// <c>sha256sum</c>.
/// </summary>
/// <remarks>
/// Use it for every hash of a text file: the agent instructions (<c>CONTOSO_INSTRUCTION_SHA</c>), the scorecard
/// guidance (the scorecard operation ID), and the question sets. Lone CR characters are hashed as they are.
/// </remarks>
public static class TextHash
{
    /// <summary>The lowercase hex SHA-256 of <paramref name="text"/> as UTF-8, with every CRLF replaced by LF.</summary>
    public static string Sha256(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Sha256(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The lowercase hex SHA-256 of UTF-8 text, with every CRLF replaced by LF.</summary>
    public static string Sha256(ReadOnlySpan<byte> utf8Text)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int index;
        while ((index = utf8Text.IndexOf("\r\n"u8)) >= 0)
        {
            hash.AppendData(utf8Text[..index]);
            utf8Text = utf8Text[(index + 1)..];
        }

        hash.AppendData(utf8Text);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    /// <summary>
    /// The lowercase hex SHA-256 of a UTF-8 text file, with every CRLF replaced by LF. The bytes are hashed as they
    /// are otherwise, byte order mark included, so a file with LF endings hashes like <c>sha256sum</c>.
    /// </summary>
    public static string Sha256File(string path) => Sha256(File.ReadAllBytes(path));
}
