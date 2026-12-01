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
    private static readonly IReadOnlyList<AIFunction> Original = ContosoTools.Create(Store, Toolset.Original);

    // Port of test_agent_tool_schemas_match_the_hosted_agent (src/agent/tests/test_trace_dataset.py).
    [Fact]
    public void Agent_tool_schemas_match_the_hosted_agent()
    {
        var schemas = ToolSchemas.ForFineTuning(Tools);

        string[] names = [.. schemas.Select(schema => schema!["function"]!["name"]!.GetValue<string>())];
        Assert.Equal(
            ["search_flights", "search_hotels", "search_car_rentals", "lookup_fixtures", "check_travel_policy", "check_connection", "extract_receipt", "prepare_itinerary", "submit_booking"],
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
        var result = await Invoke("search_hotels", """{"city": "YUL", "wheelchair": true}""", Original);

        Assert.Equal(
            """[{"id": "HT-010", "city": "YUL", "name": "Vieux Port Suites", "nightly_rate": 195, "taxes_fees_nightly": 18, "amenities": ["step_free", "wheelchair_accessible", "wifi", "quiet_room"], "wheelchair_accessible": true, "preferred_vendor": true}]""",
            result);
    }

    [Fact]
    public void Original_toolset_keeps_the_python_tool_list_and_itinerary_signature()
    {
        var schemas = ToolSchemas.ForFineTuning(Original);

        Assert.Equal(
            ["search_flights", "search_hotels", "search_car_rentals", "lookup_fixtures", "check_travel_policy", "extract_receipt", "prepare_itinerary", "submit_booking"],
            schemas.Select(schema => schema!["function"]!["name"]!.GetValue<string>()));
        var itinerary = Function(schemas, "prepare_itinerary")["parameters"]!["properties"]!.AsObject();
        Assert.False(itinerary.ContainsKey("hotel_nights"));
        Assert.False(itinerary.ContainsKey("car_days"));
    }

    [Fact]
    public async Task Fixed_toolset_names_the_currency_of_catalog_amounts()
    {
        var hotels = JsonNode.Parse(await Invoke("search_hotels", """{"city": "YUL", "wheelchair": true}"""))!.AsArray();
        var lookup = JsonNode.Parse(await Invoke("lookup_fixtures", """{"fixture_ids": ["FL-001", "CR-008", "XX-000"]}"""))!.AsArray();

        Assert.Equal("USD", hotels[0]!["currency"]!.GetValue<string>());
        Assert.Equal(["USD", "USD"], lookup.Take(2).Select(item => item!["currency"]!.GetValue<string>()));
        Assert.False(lookup[2]!.AsObject().ContainsKey("currency"));
        Assert.False(JsonNode.Parse(await Invoke("search_hotels", """{"city": "YUL", "wheelchair": true}""", Original))![0]!.AsObject().ContainsKey("currency"));
    }

    [Fact]
    public async Task Fixed_toolset_names_places_it_does_not_know()
    {
        var hotels = JsonNode.Parse(await Invoke("search_hotels", """{"city": "YTO"}"""))!.AsArray();
        var flights = JsonNode.Parse(await Invoke("search_flights", """{"origin": "Seattle", "destination": "Atlantis"}"""))!.AsArray();

        var unknown = Assert.Single(hotels)!.AsObject();
        Assert.Equal("Unknown place", unknown["error"]!.GetValue<string>());
        Assert.Equal("YTO", unknown["place"]!.GetValue<string>());
        var known = unknown["known_places"]!.AsArray().Select(place => place!.GetValue<string>()).ToList();
        Assert.Contains("YYZ Toronto", known);
        Assert.Contains("FRA Frankfurt", known);
        Assert.Equal("Atlantis", Assert.Single(flights)!["place"]!.GetValue<string>());
        Assert.Empty(JsonNode.Parse(await Invoke("search_hotels", """{"city": "YTO"}""", Original))!.AsArray());
        Assert.Contains(JsonNode.Parse(await Invoke("search_flights", """{"origin": "FRA", "destination": "Seattle"}"""))!.AsArray(), flight => flight!["error"] is null);
        Assert.NotEmpty(JsonNode.Parse(await Invoke("search_car_rentals", """{"city": "Montreal"}"""))!.AsArray());
    }

    [Fact]
    public async Task Original_toolset_books_one_unit_without_saying_so()
    {
        var itinerary = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","car_ids":["CR-008"],"flight_ids":["FL-018","FL-019"]}""", Original))!;
        var car = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","car_id":"CR-008"}""", Original))!;
        var first = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","flight_id":"FL-018"}""", Original))!;
        var second = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","flight_id":"FL-019"}""", Original))!;
        var result = JsonNode.Parse(await Invoke("submit_booking", new JsonObject
        {
            ["itinerary"] = itinerary,
            ["compliance_summary"] = new JsonObject { ["policy_checks"] = new JsonArray(car, first, second) },
        }.ToJsonString(), Original))!.AsObject();

        Assert.Equal("dry_run_success", result["status"]!.GetValue<string>());
        Assert.False(result.ContainsKey("duration_note"));
        Assert.False(result.ContainsKey("connection_note"));
    }

    [Fact]
    public async Task Connection_tool_exposes_fixture_checked_result()
    {
        var result = JsonNode.Parse(await Invoke("check_connection",
            """{"first_flight_id":"FL-018","second_flight_id":"FL-019","first_departure_date":"2027-10-11","second_departure_date":"2027-10-11"}"""))!;

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Equal(35, result["connection_minutes"]!.GetValue<int>());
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

    [Fact]
    public async Task Multi_day_itinerary_round_trips_through_the_tools()
    {
        var itinerary = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","hotel_ids":["HT-010"],"car_ids":["CR-008"],"hotel_nights":3,"car_days":2}"""))!;
        Assert.Equal(727, itinerary["estimated_cost_usd"]!.GetValue<double>());
        Assert.Equal(3, itinerary["segments"]![0]!["nights"]!.GetValue<int>());
        Assert.Equal(2, itinerary["segments"]![1]!["days"]!.GetValue<int>());
        var policy = JsonNode.Parse(await Invoke("check_travel_policy",
            """{"employee_id":"EMP-001","hotel_id":"HT-010","car_id":"CR-008"}"""))!;
        var arguments = new JsonObject { ["itinerary"] = itinerary.DeepClone(), ["compliance_summary"] = policy };
        var booked = JsonNode.Parse(await Invoke("submit_booking", arguments.ToJsonString()))!;
        Assert.Equal("dry_run_success", booked["status"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(itinerary, booked["itinerary"]));
    }

    [Theory]
    [InlineData("""{"employee_id":"EMP-001","car_ids":["CR-008"],"car_days":0}""")]
    [InlineData("""{"employee_id":"EMP-001","hotel_ids":["HT-010"],"hotel_nights":-1}""")]
    [InlineData("""{"employee_id":"EMP-001","car_days":2}""")]
    [InlineData("""{"employee_id":"EMP-001","car_ids":["CR-008"],"hotel_nights":2}""")]
    public async Task Invalid_or_unmatched_durations_are_rejected(string arguments) =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => Invoke("prepare_itinerary", arguments));

    [Fact]
    public async Task Multiple_components_require_matching_policy_evidence()
    {
        var itinerary = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","car_ids":["CR-008","CR-009"],"car_days":2}"""))!;
        var first = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","car_id":"CR-008"}"""))!;
        var second = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","car_id":"CR-009"}"""))!;
        async Task<string> Status(JsonNode trip, JsonNode evidence) =>
            JsonNode.Parse(await Invoke("submit_booking", new JsonObject
            {
                ["itinerary"] = trip.DeepClone(), ["compliance_summary"] = evidence.DeepClone(),
            }.ToJsonString()))!["status"]!.GetValue<string>();

        Assert.Equal("blocked", await Status(itinerary, first));
        var both = new JsonObject { ["policy_checks"] = new JsonArray(first.DeepClone(), second.DeepClone()) };
        Assert.Equal("dry_run_success", await Status(itinerary, both));
        var altered = itinerary.DeepClone();
        altered["estimated_cost_usd"] = 88;
        Assert.Equal("blocked", await Status(altered, both));
        altered = itinerary.DeepClone();
        altered["segments"]![0]!["days"] = 0;
        Assert.Equal("blocked", await Status(altered, both));
        altered = itinerary.DeepClone();
        altered["segments"]![0]!["daily_rate"] = 1;
        Assert.Equal("blocked", await Status(altered, both));
        altered = itinerary.DeepClone();
        altered["missing_fixture_ids"]!.AsArray().Add("CR-UNKNOWN");
        Assert.Equal("blocked", await Status(altered, both));
        var forged = both.DeepClone();
        forged["policy_checks"]![0]!["checked_inputs"]!["car_id"] = "CR-006";
        Assert.Equal("blocked", await Status(itinerary, forged));
        forged = both.DeepClone();
        forged["policy_checks"]![0]!["checked_inputs"]!["employee_id"] = "EMP-999";
        Assert.Equal("blocked", await Status(itinerary, forged));
        forged = both.DeepClone();
        forged["policy_checks"]![1]!["hard_gate_blocked"] = true;
        Assert.Equal("blocked", await Status(itinerary, forged));
        var luxury = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","car_ids":["CR-006"],"car_days":2}"""))!;
        var fakePass = first.DeepClone();
        fakePass["checked_inputs"]!["car_id"] = "CR-006";
        Assert.Equal("blocked", await Status(luxury, fakePass));
        both["hard_gate_blocked"] = true;
        Assert.Equal("blocked", await Status(itinerary, both));
    }

    [Fact]
    public async Task Legacy_single_day_estimate_is_labeled_and_incomplete_evidence_is_blocked()
    {
        var itinerary = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","car_ids":["CR-008"]}"""))!;
        var valid = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","car_id":"CR-008"}"""))!;
        async Task<JsonNode> Book(JsonNode evidence) => JsonNode.Parse(await Invoke("submit_booking", new JsonObject
        {
            ["itinerary"] = itinerary.DeepClone(), ["compliance_summary"] = evidence.DeepClone(),
        }.ToJsonString()))!;
        var result = await Book(valid);
        Assert.Equal("dry_run_success", result["status"]!.GetValue<string>());
        Assert.Contains("one unit", result["duration_note"]!.GetValue<string>());
        Assert.Equal("blocked", (await Book(JsonNode.Parse("""{"hard_gate_blocked":false}""")!))["status"]!.GetValue<string>());
        valid["errors"]!.AsArray().Add("unknown");
        Assert.Equal("blocked", (await Book(valid))["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Multiple_flights_do_not_imply_connection_validation()
    {
        var itinerary = JsonNode.Parse(await Invoke("prepare_itinerary",
            """{"employee_id":"EMP-001","flight_ids":["FL-018","FL-019"]}"""))!;
        var first = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","flight_id":"FL-018"}"""))!;
        var second = JsonNode.Parse(await Invoke("check_travel_policy", """{"employee_id":"EMP-001","flight_id":"FL-019"}"""))!;
        var result = JsonNode.Parse(await Invoke("submit_booking", new JsonObject
        {
            ["itinerary"] = itinerary,
            ["compliance_summary"] = new JsonObject { ["policy_checks"] = new JsonArray(first, second) },
        }.ToJsonString()))!;

        Assert.Equal("dry_run_success", result["status"]!.GetValue<string>());
        Assert.Contains("not validated", result["connection_note"]!.GetValue<string>());
    }

    private static async Task<string> Invoke(string name, string arguments, IReadOnlyList<AIFunction>? tools = null)
    {
        var function = (tools ?? Tools).Single(tool => tool.Name == name);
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
