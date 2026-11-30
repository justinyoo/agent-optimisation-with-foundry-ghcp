using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// Port of src/agent/tests/test_switch_agent_version.py, plus the update rule and report of switch-agent-version.py.
public sealed class AgentVersionSwitchTests
{
    [Fact]
    public void StatusValue_normalizes_sdk_enum_and_string()
    {
        Assert.Equal("active", AgentVersionSwitch.StatusValue(new ExtensibleStatus("Active")));
        Assert.Equal("active", AgentVersionSwitch.StatusValue("active"));
        Assert.Equal("none", AgentVersionSwitch.StatusValue(null));
    }

    [Fact]
    public void Apply_moves_the_endpoint_only_when_another_version_is_live()
    {
        Assert.True(AgentVersionSwitch.NeedsUpdate(apply: true, previousVersion: "2", targetVersion: "3"));
        Assert.False(AgentVersionSwitch.NeedsUpdate(apply: true, previousVersion: "3", targetVersion: "3"));
        Assert.False(AgentVersionSwitch.NeedsUpdate(apply: false, previousVersion: "2", targetVersion: "3"));
        Assert.Equal(
            """{"agent":"contoso-travel","previous_version":"2","target_version":"3","target_status":"active","applied":true,"verified_version":"3"}""",
            AgentVersionSwitch.Report("contoso-travel", "2", "3", "active", applied: true, verifiedVersion: "3").ToJsonString());
    }

    // Like the SDK's AgentVersionStatus: an extensible enum whose ToString() is the wire value.
    private readonly record struct ExtensibleStatus(string Value)
    {
        public override string ToString() => Value;
    }
}
