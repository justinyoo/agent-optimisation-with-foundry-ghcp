using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using Xunit;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

// Expected strings come from CPython 3.12's json.dumps and repr.
public sealed class PythonJsonTests
{
    private const string Sample = """
        {"b": [1, 1.50, -0.0, 1e16, 1e-5, 0.1, 100, 1E2, true, null], "a": "\u00e9\u6771\ud83d\ude00\u007f\t\"\\/", "\ue000": 1, "\ud83d\ude00": 2, "A": {"z": {}, "y": []}}
        """;

    [Fact]
    public void Canonical_form_matches_sort_keys_and_compact_separators()
    {
        var canonical = PythonJson.Dumps(JsonNode.Parse(Sample), sortKeys: true, itemSeparator: ",", keySeparator: ":");

        Assert.Equal(
            """{"A":{"y":[],"z":{}},"a":"\u00e9\u6771\ud83d\ude00\u007f\t\"\\/","b":[1,1.5,-0.0,1e+16,1e-05,0.1,100,100.0,true,null],"\ue000":1,"\ud83d\ude00":2}""",
            canonical);
    }

    [Fact]
    public void Default_form_matches_the_python_tool_output()
    {
        var text = PythonJson.Dumps(JsonNode.Parse(Sample), ensureAscii: false);

        Assert.Equal(
            "{\"b\": [1, 1.5, -0.0, 1e+16, 1e-05, 0.1, 100, 100.0, true, null], \"a\": \"\u00e9\u6771\ud83d\ude00\u007f\\t\\\"\\\\/\", \"\ue000\": 1, \"\ud83d\ude00\": 2, \"A\": {\"z\": {}, \"y\": []}}",
            text);
    }

    [Theory]
    [InlineData(0.0, "0.0")]
    [InlineData(-0.0, "-0.0")]
    [InlineData(1e16, "1e+16")]
    [InlineData(1e15, "1000000000000000.0")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-05")]
    [InlineData(1.0 / 3, "0.3333333333333333")]
    [InlineData(0.1 + 0.2, "0.30000000000000004")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(double.MaxValue, "1.7976931348623157e+308")]
    [InlineData(1289.0, "1289.0")]
    [InlineData(123456789012345678.0, "1.2345678901234568e+17")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    [InlineData(double.NaN, "NaN")]
    public void Floats_are_written_like_python(double value, string expected) =>
        Assert.Equal(expected, PythonJson.FormatFloat(value));

    [Fact]
    public void Booking_reference_matches_the_python_agent()
    {
        var itinerary = new ItineraryTools(Store).PrepareItinerary("EMP-001", flightIds: ["FL-001"], hotelIds: ["HT-001"], carIds: ["CR-001"]);

        var booking = ItineraryTools.SubmitBooking(itinerary, complianceSummary: new JsonObject { ["hard_gate_blocked"] = false, ["decisions"] = new JsonArray() });

        Assert.Equal("CT-DRY-43387DB45C", booking["reservation_ref"]!.GetValue<string>());
        Assert.Equal("1289.0", PythonJson.Dumps(itinerary["estimated_cost_usd"]));
    }
}
