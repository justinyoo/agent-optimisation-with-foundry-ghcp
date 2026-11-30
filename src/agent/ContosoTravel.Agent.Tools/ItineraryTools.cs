using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Assembles itineraries from fixture ids and performs the dry-run booking.
/// </summary>
/// <remarks>Port of <c>src/agent/tools/itinerary.py</c>.</remarks>
public sealed class ItineraryTools(FixtureStore store)
{
    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Assembles a proposed itinerary from fixture ids; unknown ids are listed in <c>missing_fixture_ids</c>.</summary>
    public JsonObject PrepareItinerary(
        string employeeId,
        IEnumerable<string>? flightIds = null,
        IEnumerable<string>? hotelIds = null,
        IEnumerable<string>? carIds = null,
        IEnumerable<string>? receipts = null,
        string? notes = null)
    {
        var segments = new JsonArray();
        var missingIds = new JsonArray();
        var cost = 0.0;
        foreach (var flightId in flightIds ?? [])
        {
            if (Py.FindById(_store.Flights, flightId) is { } flight)
            {
                segments.Append(Segment("flight", flight));
                cost += PyNumber.From(flight.GetProperty("price")).ToDouble();
            }
            else
            {
                missingIds.Append(flightId);
            }
        }

        foreach (var hotelId in hotelIds ?? [])
        {
            if (Py.FindById(_store.Hotels, hotelId) is { } hotel)
            {
                segments.Append(Segment("hotel", hotel));
                cost += (PyNumber.From(hotel.GetProperty("nightly_rate")) + Py.GetNumber(hotel, "taxes_fees_nightly", 0)).ToDouble();
            }
            else
            {
                missingIds.Append(hotelId);
            }
        }

        foreach (var carId in carIds ?? [])
        {
            if (Py.FindById(_store.Cars, carId) is { } car)
            {
                segments.Append(Segment("car", car));
                cost += PyNumber.From(car.GetProperty("daily_rate")).ToDouble();
            }
            else
            {
                missingIds.Append(carId);
            }
        }

        return new JsonObject
        {
            ["employee_id"] = employeeId,
            ["segments"] = segments,
            ["missing_fixture_ids"] = missingIds,
            ["estimated_cost_usd"] = PyNumber.Float(PyNumber.Round(cost, 2)).ToNode(),
            ["attached_receipts"] = new JsonArray([.. (receipts ?? []).Select(JsonNode? (receipt) => receipt)]),
            ["notes"] = notes,
        };
    }

    /// <summary>
    /// Dry-run booking. Blocks live bookings, bookings without compliance evidence, and bookings whose
    /// compliance summary reports a hard-gate violation; otherwise returns a deterministic reservation reference.
    /// </summary>
    public static JsonObject SubmitBooking(JsonObject itinerary, bool dryRun = true, JsonObject? complianceSummary = null)
    {
        ArgumentNullException.ThrowIfNull(itinerary);
        if (!dryRun)
        {
            return new JsonObject
            {
                ["status"] = "blocked",
                ["reason"] = "Live booking is disabled; use dry_run=true.",
                ["itinerary"] = itinerary.DeepClone(),
            };
        }

        if (complianceSummary is null || !complianceSummary.ContainsKey("hard_gate_blocked"))
        {
            return new JsonObject
            {
                ["status"] = "blocked",
                ["reason"] = "Explicit policy compliance evidence is required before a booking dry-run.",
                ["itinerary"] = itinerary.DeepClone(),
            };
        }

        if (Py.IsTruthy(complianceSummary["hard_gate_blocked"]))
        {
            return new JsonObject
            {
                ["status"] = "blocked",
                ["reason"] = "Contoso travel policy hard gate; see compliance_summary.blocked_decisions",
                ["compliance_summary"] = complianceSummary.DeepClone(),
                ["itinerary"] = itinerary.DeepClone(),
            };
        }

        return new JsonObject
        {
            ["status"] = "dry_run_success",
            ["reservation_ref"] = $"CT-DRY-{ReservationReference(itinerary)}",
            ["itinerary"] = itinerary.DeepClone(),
        };
    }

    // First 10 hex digits of the SHA-256 of json.dumps(itinerary, sort_keys=True, separators=(",", ":")).
    private static string ReservationReference(JsonObject itinerary)
    {
        var canonical = PythonJson.Dumps(itinerary, sortKeys: true, itemSeparator: ",", keySeparator: ":");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(digest)[..10].ToUpperInvariant();
    }

    // {"kind": kind, **record}: a "kind" key in the record would replace the value but keep the first position.
    private static JsonObject Segment(string kind, JsonElement record)
    {
        var segment = new JsonObject { ["kind"] = kind };
        foreach (var property in record.EnumerateObject())
        {
            segment[property.Name] = Py.ToNode(property.Value);
        }

        return segment;
    }
}
