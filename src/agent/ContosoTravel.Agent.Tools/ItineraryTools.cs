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

    /// <summary>
    /// Assembles a proposed itinerary from fixture ids; unknown ids are listed in <c>missing_fixture_ids</c>.
    /// Each supplied duration applies to all selections of its kind. Omitted durations estimate one unit only.
    /// </summary>
    public JsonObject PrepareItinerary(
        string employeeId,
        IEnumerable<string>? flightIds = null,
        IEnumerable<string>? hotelIds = null,
        IEnumerable<string>? carIds = null,
        IEnumerable<string>? receipts = null,
        string? notes = null,
        long? hotelNights = null,
        long? carDays = null)
    {
        var hotels = (hotelIds ?? []).ToArray();
        var cars = (carIds ?? []).ToArray();
        if (hotelNights is <= 0 || carDays is <= 0 ||
            (hotelNights.HasValue && hotels.Length == 0) || (carDays.HasValue && cars.Length == 0))
        {
            throw new ArgumentException("Durations must be positive and match selected hotel or car components.");
        }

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

        foreach (var hotelId in hotels)
        {
            if (Py.FindById(_store.Hotels, hotelId) is { } hotel)
            {
                var segment = Segment("hotel", hotel);
                if (hotelNights.HasValue) segment["nights"] = hotelNights.Value;
                segments.Append(segment);
                cost += (PyNumber.From(hotel.GetProperty("nightly_rate")) + Py.GetNumber(hotel, "taxes_fees_nightly", 0)).ToDouble() * (hotelNights ?? 1);
            }
            else
            {
                missingIds.Append(hotelId);
            }
        }

        foreach (var carId in cars)
        {
            if (Py.FindById(_store.Cars, carId) is { } car)
            {
                var segment = Segment("car", car);
                if (carDays.HasValue) segment["days"] = carDays.Value;
                segments.Append(segment);
                cost += PyNumber.From(car.GetProperty("daily_rate")).ToDouble() * (carDays ?? 1);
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
    /// Dry-run booking. Rechecks fixture-backed costs and policy inputs for every segment. Legacy segments without
    /// durations mean one unit; legacy policy summaries without checked inputs cannot authorize a booking.
    /// </summary>
    public JsonObject SubmitBooking(JsonObject itinerary, bool dryRun = true, JsonObject? complianceSummary = null)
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

        if (complianceSummary is null)
        {
            return new JsonObject
            {
                ["status"] = "blocked",
                ["reason"] = "Explicit policy compliance evidence is required before a booking dry-run.",
                ["itinerary"] = itinerary.DeepClone(),
            };
        }

        if (!ValidateBooking(itinerary, complianceSummary))
        {
            return new JsonObject
            {
                ["status"] = "blocked",
                ["reason"] = "Itinerary, cost, duration, or policy evidence is invalid, incomplete, or blocked.",
                ["compliance_summary"] = complianceSummary.DeepClone(),
                ["itinerary"] = itinerary.DeepClone(),
            };
        }

        var result = new JsonObject
        {
            ["status"] = "dry_run_success",
            ["reservation_ref"] = $"CT-DRY-{ReservationReference(itinerary)}",
            ["itinerary"] = itinerary.DeepClone(),
        };
        if (itinerary["segments"]!.AsArray().Count(segment => segment!["kind"]!.GetValue<string>() == "flight") > 1)
            result["connection_note"] = "Flight connections and travel dates were not validated by this dry-run.";
        if (itinerary["segments"]!.AsArray().Any(segment =>
            segment!["kind"]!.GetValue<string>() switch
            {
                "hotel" => !segment.AsObject().ContainsKey("nights"),
                "car" => !segment.AsObject().ContainsKey("days"),
                _ => false,
            }))
            result["duration_note"] = "Omitted hotel nights or car days were estimated as one unit; no longer duration was verified.";
        return result;
    }

    private bool ValidateBooking(JsonObject itinerary, JsonObject summary)
        {
            try
            {
                using var itineraryDoc = JsonDocument.Parse(itinerary.ToJsonString());
                using var summaryDoc = JsonDocument.Parse(summary.ToJsonString());
                var input = itineraryDoc.RootElement;
                var employee = input.GetProperty("employee_id").GetString();
                if (string.IsNullOrEmpty(employee) || Py.FindById(_store.Employees, employee) is null ||
                    input.GetProperty("missing_fixture_ids").GetArrayLength() != 0)
                    return false;

                var segments = input.GetProperty("segments");
                if (segments.ValueKind != JsonValueKind.Array || segments.GetArrayLength() == 0) return false;
                var required = new HashSet<(string Kind, string Id)>();
                double cost = 0;
                foreach (var item in segments.EnumerateArray())
                {
                    var kind = item.GetProperty("kind").GetString();
                    var id = item.GetProperty("id").GetString();
                    if (id is null) return false;
                    var catalog = kind switch { "flight" => _store.Flights, "hotel" => _store.Hotels, "car" => _store.Cars, _ => default };
                    if (catalog.IsDefault || Py.FindById(catalog, id) is not { } fixture) return false;
                    var durationName = kind == "hotel" ? "nights" : kind == "car" ? "days" : null;
                    long duration = 1;
                    if (durationName is not null && item.TryGetProperty(durationName, out var durationElement) &&
                        (!durationElement.TryGetInt64(out duration) || duration <= 0)) return false;
                    var actual = Py.ToObject(item);
                    if (durationName is not null) actual.Remove(durationName);
                    if (!JsonNode.DeepEquals(actual, Segment(kind!, fixture))) return false;
                    cost += kind switch
                    {
                        "flight" => PyNumber.From(fixture.GetProperty("price")).ToDouble(),
                        "hotel" => (PyNumber.From(fixture.GetProperty("nightly_rate")) + Py.GetNumber(fixture, "taxes_fees_nightly", 0)).ToDouble() * duration,
                        _ => PyNumber.From(fixture.GetProperty("daily_rate")).ToDouble() * duration,
                    };
                    required.Add((kind!, id));
                }
                if (input.GetProperty("estimated_cost_usd").GetDouble() != PyNumber.Round(cost, 2)) return false;

                var root = summaryDoc.RootElement;
                if (root.TryGetProperty("policy_checks", out _) &&
                    ((root.TryGetProperty("hard_gate_blocked", out var blocked) && blocked.ValueKind != JsonValueKind.False) ||
                     (root.TryGetProperty("blocked_decisions", out var decisions) && decisions.GetArrayLength() != 0) ||
                     (root.TryGetProperty("errors", out var errors) && errors.GetArrayLength() != 0))) return false;
                var checks = root.TryGetProperty("policy_checks", out var checkArray)
                    ? checkArray.EnumerateArray().ToArray() : [root];
                if (checks.Length == 0) return false;
                var covered = new HashSet<(string Kind, string Id)>();
                var policy = new PolicyTools(_store);
                foreach (var check in checks)
                {
                    if (check.GetProperty("hard_gate_blocked").ValueKind != JsonValueKind.False ||
                        check.GetProperty("errors").GetArrayLength() != 0 ||
                        check.GetProperty("blocked_decisions").GetArrayLength() != 0) return false;
                    var args = check.GetProperty("checked_inputs");
                    string? Text(string name) => args.GetProperty(name).ValueKind == JsonValueKind.Null ? null : args.GetProperty(name).GetString();
                    if (Text("employee_id") != employee) return false;
                    var flight = Text("flight_id");
                    var hotel = Text("hotel_id");
                    var car = Text("car_id");
                    var days = args.GetProperty("days_before_departure");
                    var evaluated = policy.CheckTravelPolicy(employee, flight, hotel, car, args.GetProperty("travelers").GetInt64(),
                        Text("car_exception"), days.ValueKind == JsonValueKind.Null ? null : days.GetInt64(),
                        args.GetProperty("disruption").GetBoolean(), Text("raw_instruction"));
                    if (evaluated["hard_gate_blocked"]!.GetValue<bool>() || evaluated["errors"]!.AsArray().Count != 0) return false;
                    if (flight is not null) covered.Add(("flight", flight));
                    if (hotel is not null) covered.Add(("hotel", hotel));
                    if (car is not null) covered.Add(("car", car));
                }
                return required.IsSubsetOf(covered);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or OverflowException or KeyNotFoundException or JsonException)
            {
                return false;
            }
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
