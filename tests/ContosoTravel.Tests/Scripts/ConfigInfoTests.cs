using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public sealed class ConfigInfoTests : IDisposable
{
    private readonly string configs = Directory.CreateTempSubdirectory("contoso-config-info-").FullName;

    public void Dispose() => Directory.Delete(configs, recursive: true);

    [Fact]
    public void VersionLabels_MapEveryLabelToItsKey_AndRejectOthersLikeTheShell()
    {
        Assert.Equal(
            ["V1", "V2", "V2_QUALITY", "V2_ALT", "V3", "V3_ROUTER", "V3_STUDENT", "V3_TOOLS", "V3_TOOLS_STUDENT", "V4"],
            VersionLabels.All.Select(VersionLabels.Key));
        Assert.Equal("CONTOSO_CONFIG_V3_TOOLS", VersionLabels.ConfigVariable("v3-tools"));
        Assert.Equal("CONTOSO_TOOLSET_V3_TOOLS", VersionLabels.ToolsetVariable("v3-tools"));

        var unknown = Assert.Throws<ScriptException>(() => VersionLabels.Key("V1"));
        Assert.Equal(2, unknown.ExitCode);
        Assert.Equal("Unknown label V1. Use v1, v2, v2-quality, v2-alt, v3, v3-router, v3-student, v3-tools, v3-tools-student, or v4.", unknown.Message);
    }

    [Fact]
    public void ResultQuery_PrintsTheNamedFieldsAsLines()
    {
        var result = new JsonObject { ["version"] = "3", ["model"] = null, ["built"] = true, ["rows"] = 12, ["tags"] = new JsonArray("a") };

        Assert.Equal("3\n\ntrue\n12\n[\"a\"]\n", ResultQuery.Format(result, "version, model,built,rows,tags"));
        var unknown = Assert.Throws<ScriptException>(() => ResultQuery.Format(result, "version,nope"));
        Assert.Equal(2, unknown.ExitCode);
        Assert.Equal("Unknown --query field nope. Fields: version, model, built, rows, tags.", unknown.Message);
    }

    [Fact]
    public void Describe_FollowsInstructionFileToTheBaseline_AndHashesLikeTheAgent()
    {
        Directory.CreateDirectory(Path.Combine(configs, "baseline"));
        Directory.CreateDirectory(Path.Combine(configs, "cand_mini"));
        File.WriteAllText(Path.Combine(configs, "baseline", "metadata.yaml"), "model: gpt-5.4\ninstruction_file: instructions.md\n");
        File.WriteAllText(Path.Combine(configs, "baseline", "instructions.md"), "Line one\r\nline two\r\n");
        File.WriteAllText(Path.Combine(configs, "cand_mini", "metadata.yaml"), "model: gpt-5.4-mini\ninstruction_file: ../baseline/instructions.md\n");

        var candidate = AgentConfigFolder.Describe(configs, "cand_mini");

        Assert.True(candidate.Exists);
        Assert.Equal("gpt-5.4-mini", candidate.Model);
        Assert.Equal("../baseline/instructions.md", candidate.InstructionName);
        Assert.Equal(Path.Combine(configs, "baseline", "instructions.md"), candidate.InstructionFile);
        Assert.Equal(TextHash.Sha256("Line one\nline two"), candidate.InstructionSha);
        Assert.Equal(candidate.InstructionSha, AgentConfigFolder.Describe(configs, "baseline").InstructionSha);
        Assert.False(AgentConfigFolder.Describe(configs, "cand_missing").Exists);
        Assert.Equal(2, Assert.Throws<ScriptException>(() => AgentConfigFolder.Describe(configs, "../baseline")).ExitCode);
    }
}
