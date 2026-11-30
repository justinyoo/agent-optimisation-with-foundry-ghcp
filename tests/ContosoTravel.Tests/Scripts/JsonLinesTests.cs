using System.Text;
using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class JsonLinesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("contoso-jsonl-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void WriteAppendRead_RoundTripsUtf8LinesWithoutEscapingText()
    {
        var path = Path.Combine(folder, "nested", "answers.jsonl");

        JsonLines.Write(path, [new Answer("Q-1", "서울 출장 <ok> & \"done\"", 1.5)]);
        File.AppendAllText(path, "\n");
        JsonLines.Append(path, new Answer("Q-2", "é", null));

        Assert.Equal(
            Encoding.UTF8.GetBytes(
                "{\"question_id\":\"Q-1\",\"text\":\"서울 출장 <ok> & \\\"done\\\"\",\"seconds\":1.5}\n" +
                "\n" +
                "{\"question_id\":\"Q-2\",\"text\":\"é\",\"seconds\":null}\n"),
            File.ReadAllBytes(path));
        Answer[] expected = [new("Q-1", "서울 출장 <ok> & \"done\"", 1.5), new("Q-2", "é", null)];
        Assert.Equal(expected, JsonLines.Read<Answer>(path));
        Assert.Equal("Q-2", (string?)JsonLines.Read(path)[1]["question_id"]);
    }

    [Fact]
    public void Read_NamesTheFileAndLineOfABadRow()
    {
        var path = Path.Combine(folder, "bad.jsonl");
        File.WriteAllText(path, "{\"ok\":true}\n\n{\"ok\":\n");

        var error = Assert.Throws<InvalidDataException>(() => JsonLines.Read(path));

        Assert.StartsWith($"{path}:3: ", error.Message);
    }

    private sealed record Answer(string QuestionId, string Text, double? Seconds);
}
