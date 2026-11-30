using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using Xunit;
using Microsoft.Extensions.AI;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

public sealed class ContosoToolsTests
{
    private static readonly IReadOnlyList<AIFunction> Tools = ContosoTools.Create(Store);

    // Port of test_agent_tool_schemas_match_the_hosted_agent (src/agent/tests/test_trace_dataset.py).
    [Fact]
    public void Agent_tool_schemas_match_the_hosted_agent()
    {
        var schemas = ToolSchemas.ForFineTuning(Tools);

        string[] names = [.. schemas.Select(schema => schema!["function"]!["name"]!.GetValue<string>())];
        Assert.Equal(
            ["search_flights", "search_hotels", "search_car_rentals", "lookup_fixtures", "check_travel_policy", "extract_receipt", "prepare_itinerary", "submit_booking"],
            names);
        Assert.All(schemas, schema =>
        {
            Assert.Equal("function", schema!["type"]!.GetValue<string>());
            Assert.NotNull(schema["function"]!["parameters"]);
        });
    }

    // Port of test_tool_schemas_use_the_plain_fine_tuning_format (src/agent/tests/test_trace_dataset.py).
    [Fact]
    public void Tool_schemas_use_the_plain_fine_tuning_format()
    {
        var schemas = ToolSchemas.ForFineTuning(Tools);
        var text = schemas.ToJsonString();

        Assert.DoesNotContain("\"title\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"default\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"anyOf\"", text, StringComparison.Ordinal);
        Assert.Equal("string", Function(schemas, "search_flights")["parameters"]!["properties"]!["cabin"]!["type"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(new JsonObject(), Function(schemas, "submit_booking")["parameters"]!["properties"]!["itinerary"]!["properties"]));
        Assert.All(Objects(schemas), node =>
        {
            Assert.True(node.ContainsKey("required"));
            Assert.True(node.ContainsKey("properties"));
        });
    }

    [Fact]
    public async Task Tools_return_the_json_text_of_the_python_tools()
    {
        var result = await Invoke("search_hotels", """{"city": "YUL", "wheelchair": true}""");

        Assert.Equal(
            """[{"id": "HT-010", "city": "YUL", "name": "Vieux Port Suites", "nightly_rate": 195, "taxes_fees_nightly": 18, "amenities": ["step_free", "wheelchair_accessible", "wifi", "quiet_room"], "wheelchair_accessible": true, "preferred_vendor": true}]""",
            result);
    }

    [Theory]
    [InlineData("""{"car_id": "CR-003", "travelers": "3"}""", false)]
    [InlineData("""{"car_id": "CR-003", "travelers": 3.0}""", false)]
    [InlineData("""{"car_id": "CR-003", "travelers": "1_0"}""", false)]
    [InlineData("""{"car_id": "CR-003", "travelers": true}""", true)]
    [InlineData("""{"car_id": "CR-003", "travelers": 3, "disruption": "Yes"}""", false)]
    public async Task Scalar_arguments_are_coerced_like_pydantic(string arguments, bool blocked)
    {
        var result = JsonNode.Parse(await Invoke("check_travel_policy", arguments))!;

        Assert.Equal(blocked, result["hard_gate_blocked"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("check_travel_policy", """{"travelers": 3.5}""")]
    [InlineData("check_travel_policy", """{"travelers": "3e2"}""")]
    [InlineData("check_travel_policy", """{"disruption": " true"}""")]
    [InlineData("search_flights", """{"origin": null, "destination": "PAR"}""")]
    [InlineData("lookup_fixtures", """{"fixture_ids": ["FL-001", null]}""")]
    [InlineData("submit_booking", """{"itinerary": "{}"}""")]
    public async Task Invalid_arguments_are_rejected_like_pydantic(string tool, string arguments)
    {
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Invoke(tool, arguments));
    }

    private static async Task<string> Invoke(string name, string arguments)
    {
        var function = Tools.Single(tool => tool.Name == name);
        using var document = JsonDocument.Parse(arguments);
        var values = new AIFunctionArguments();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            values[property.Name] = property.Value.Clone();
        }

        return Assert.IsType<string>(await function.InvokeAsync(values, TestContext.Current.CancellationToken));
    }

    private static JsonNode Function(JsonArray schemas, string name) =>
        schemas.Single(schema => schema!["function"]!["name"]!.GetValue<string>() == name)!["function"]!;

    private static IEnumerable<JsonObject> Objects(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj["type"] is JsonValue type && type.GetValueKind() == JsonValueKind.String && type.GetValue<string>() == "object")
            {
                yield return obj;
            }

            foreach (var (_, value) in obj)
            {
                foreach (var child in Objects(value))
                {
                    yield return child;
                }
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                foreach (var child in Objects(item))
                {
                    yield return child;
                }
            }
        }
    }
}
