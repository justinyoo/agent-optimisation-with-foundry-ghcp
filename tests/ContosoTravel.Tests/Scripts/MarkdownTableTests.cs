using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class MarkdownTableTests
{
    [Fact]
    public void Render_WritesTheSameTextAsThePythonScripts()
    {
        var table = MarkdownTable.Render(
            ["Dimension (1-5)", "v1", "v2"],
            [["`policy_accuracy`", "4.50", "—"], ["`a|b`", "3.00"]],
            [ColumnAlign.Left, ColumnAlign.Right, ColumnAlign.Right]);

        Assert.Equal(
            "| Dimension (1-5) | v1 | v2 |\n" +
            "|---|---:|---:|\n" +
            "| `policy_accuracy` | 4.50 | — |\n" +
            "| `a\\|b` | 3.00 |  |",
            table);
    }

    [Fact]
    public void Render_Padded_CountsHangulAsTwoColumns()
    {
        var table = MarkdownTable.Render(["Name", "Score"], [["한글", "4.5"], ["easy", "10"]], [ColumnAlign.Left, ColumnAlign.Right], padded: true);

        Assert.Equal(
            "| Name | Score |\n" +
            "|------|------:|\n" +
            "| 한글 |   4.5 |\n" +
            "| easy |    10 |",
            table);
    }
}
