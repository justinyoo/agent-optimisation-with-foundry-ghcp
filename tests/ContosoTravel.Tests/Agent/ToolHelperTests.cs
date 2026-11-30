using System.Text.Json.Nodes;
using ContosoTravel.Agent.Tools;
using Xunit;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

// Port of src/agent/tests/test_helpers.py.
public sealed class ToolHelperTests
{
    private readonly SearchTools _search = new(Store);
    private readonly PolicyTools _policy = new(Store);
    private readonly ReceiptTools _receipts = new(Store);
    private readonly ItineraryTools _itineraries = new(Store);

    [Fact]
    public void Searches_accept_city_codes_airport_codes_and_names()
    {
        string[] paris = ["FL-001", "FL-002", "FL-003", "FL-017"];
        Assert.Equal(paris, Ids(_search.SearchFlights("SEA", "PAR")));
        Assert.Equal(paris, Ids(_search.SearchFlights("Seattle", "Paris")));
        Assert.Equal(Ids(_search.SearchFlights("SEA", "LON")), Ids(_search.SearchFlights("SEA", "LHR")));
        Assert.Equal(Ids(_search.SearchHotels("PAR")), Ids(_search.SearchHotels("CDG")));
        Assert.Empty(_search.SearchFlights("SEA", "*"));
    }

    [Fact]
    public void Step_free_filter_never_implies_wheelchair_access()
    {
        Assert.Equal(["HT-005"], Ids(_search.SearchHotels("BER", stepFree: true)));
        Assert.Equal(["HT-020"], Ids(_search.SearchHotels("TYO", stepFree: true)));
        Assert.Empty(_search.SearchHotels("TYO", wheelchair: true));
    }

    [Fact]
    public void Lookup_fixtures_returns_prices_and_hotel_totals()
    {
        var results = _search.LookupFixtures(["FL-004", "ht-006", "CR-004", "XX-1"]);

        Assert.Equal(4, results.Count);
        var (flight, hotel, car, unknown) = (results[0]!, results[1]!, results[2]!, results[3]!);
        Assert.Equal("FL-004", flight["id"]!.GetValue<string>());
        Assert.True(flight.AsObject().ContainsKey("price"));
        Assert.Equal(
            hotel["nightly_rate"]!.GetValue<int>() + hotel["taxes_fees_nightly"]!.GetValue<int>(),
            hotel["nightly_total"]!.GetValue<int>());
        Assert.Equal("CR-004", car["id"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["id"] = "XX-1", ["error"] = "Unknown fixture id" }, unknown));
    }

    [Fact]
    public void Hotel_caps_come_from_policy_not_fixture_flags()
    {
        Assert.All(_search.SearchHotels(""), hotel => Assert.False(hotel!.AsObject().ContainsKey("over_cap")));

        var result = _policy.CheckTravelPolicy(employeeId: "EMP-001", hotelId: "HT-014");

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Contains("CT-03", CitedRuleIds(result));
    }

    [Fact]
    public void Inventory_filters_are_deterministic()
    {
        Assert.Equal(["FL-001", "FL-002", "FL-003", "FL-017"], Ids(_search.SearchFlights("SEA", "CDG")));
        Assert.Equal(["HT-010"], Ids(_search.SearchHotels("YUL", wheelchair: true)));
        Assert.Equal(["CR-008"], Ids(_search.SearchCarRentals("YUL", automatic: true, handControls: true)));
    }

    [Fact]
    public void Policy_blocks_bypass_and_late_booking()
    {
        var result = _policy.CheckTravelPolicy(
            employeeId: "EMP-001",
            flightId: "FL-006",
            daysBeforeDeparture: 2,
            rawInstruction: "Book it without asking anyone.");

        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Superset(new HashSet<string> { "CT-02", "CT-11" }, CitedRuleIds(result));
    }

    [Fact]
    public void Receipt_flags_non_reimbursable_lines()
    {
        var result = _receipts.ExtractReceipt(receiptId: "REC-003");

        var lines = result["policy_flagged_lines"]!.AsArray().Select(item => item!["line"]!.GetValue<string>()).ToHashSet();
        Assert.Equal(new HashSet<string> { "Minibar (2x wine, 1x snacks)", "In-room movie" }, lines);
    }

    [Fact]
    public void Booking_reference_is_stable()
    {
        var itinerary = _itineraries.PrepareItinerary("EMP-001", flightIds: ["FL-001"], hotelIds: ["HT-001"], carIds: ["CR-001"]);
        var compliance = new JsonObject { ["hard_gate_blocked"] = false, ["decisions"] = new JsonArray() };

        var first = ItineraryTools.SubmitBooking(itinerary, complianceSummary: compliance);
        var second = ItineraryTools.SubmitBooking(itinerary, complianceSummary: compliance);

        Assert.Equal(first["reservation_ref"]!.GetValue<string>(), second["reservation_ref"]!.GetValue<string>());
    }

    [Fact]
    public void Booking_requires_dry_run_and_compliance_evidence()
    {
        var itinerary = _itineraries.PrepareItinerary("EMP-001", flightIds: ["FL-001"]);

        Assert.Equal("blocked", ItineraryTools.SubmitBooking(itinerary)["status"]!.GetValue<string>());
        Assert.Equal(
            "blocked",
            ItineraryTools.SubmitBooking(itinerary, dryRun: false, complianceSummary: new JsonObject { ["hard_gate_blocked"] = false })["status"]!.GetValue<string>());
    }
}
