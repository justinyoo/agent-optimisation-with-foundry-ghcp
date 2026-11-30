using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Shared;

public sealed class TextHashTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("contoso-hash-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void Sha256_HashesCrlfAsLf_SoBothCheckoutsMatchSha256sumOfTheLfFile()
    {
        const string lf = "Contoso travel\nline two\n";
        // printf 'Contoso travel\nline two\n' | sha256sum
        const string sha256sum = "6e32fd17cadc7f6bcf1efa804df2944c604709a573947f6cba657f15a10d4f5a";
        var crlf = lf.Replace("\n", "\r\n", StringComparison.Ordinal);
        var lfFile = Path.Combine(folder, "lf.md");
        var crlfFile = Path.Combine(folder, "crlf.md");
        File.WriteAllText(lfFile, lf);
        File.WriteAllText(crlfFile, crlf);

        Assert.Equal(sha256sum, TextHash.Sha256(lf));
        Assert.Equal(sha256sum, TextHash.Sha256(crlf));
        Assert.Equal(sha256sum, TextHash.Sha256File(lfFile));
        Assert.Equal(sha256sum, TextHash.Sha256File(crlfFile));
        Assert.NotEqual(sha256sum, TextHash.Sha256(lf.Replace("\n", "\r", StringComparison.Ordinal)));
    }
}
