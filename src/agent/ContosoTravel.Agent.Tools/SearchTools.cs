using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Searches the deterministic fixture inventory without external APIs.
/// </summary>
/// <remarks>
/// Port of <c>src/agent/tools/search.py</c>. Places match by city code, airport code, or city name
/// (<c>CDG</c>, <c>PAR</c>, and <c>Paris</c> are the same place). Results are new copies of the fixture records.
/// </remarks>
public sealed class SearchTools(FixtureStore store)
{
    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Normalizes a city code, airport code, or city name to the fixture city code (CDG becomes PAR).</summary>
    public string PlaceCode(string? value)
    {
        var text = PyText.Strip(value ?? "");
        var code = PyText.Upper(text);
        var byName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var city in _store.Cities)
        {
            byName[PyText.Lower(city.GetProperty("name").GetString()!)] = city.GetProperty("code").GetString()!;
        }

        if (byName.ContainsValue(code))
        {
            return code;
        }

        foreach (var airport in _store.Airports)
        {
            if (Py.AsString(airport.GetProperty("iata")) == code)
            {
                return byName.GetValueOrDefault(PyText.Lower(airport.GetProperty("city").GetString()!), code);
            }
        }

        return byName.GetValueOrDefault(PyText.Lower(text), code);
    }

    /// <summary>True when <paramref name="value"/> names a fixture city or airport, by code or by city name.</summary>
    public bool IsKnownPlace(string? value)
    {
        var code = PlaceCode(value);
        return _store.Cities.Any(city => city.GetProperty("code").GetString() == code)
            || _store.Airports.Any(airport => Py.AsString(airport.GetProperty("iata")) == code);
    }

    /// <summary>
    /// The places the fixtures know, as <c>CODE Name</c>: every city, then the airports of cities that have no city
    /// record (<c>FRA Frankfurt</c>).
    /// </summary>
    public IReadOnlyList<string> KnownPlaces()
    {
        var cities = _store.Cities.Select(city => (Code: city.GetProperty("code").GetString()!, Name: city.GetProperty("name").GetString()!)).ToList();
        var names = cities.Select(city => PyText.Lower(city.Name)).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. cities.Select(city => $"{city.Code} {city.Name}"),
            .. _store.Airports
                .Where(airport => !names.Contains(PyText.Lower(airport.GetProperty("city").GetString()!)))
                .Select(airport => $"{Py.AsString(airport.GetProperty("iata"))} {airport.GetProperty("city").GetString()}"),
        ];
    }

    /// <summary>Returns matching flights. Never fabricates a route.</summary>
    public JsonArray SearchFlights(
        string? origin,
        string? dest,
        string? cabin = null,
        string? departAfterHhmm = null,
        bool? refundable = null,
        bool preferredOnly = false)
    {
        var results = new JsonArray();
        foreach (var flight in _store.Flights)
        {
            if (!SamePlace(flight.GetProperty("origin"), origin)
                || !SamePlace(flight.GetProperty("dest"), dest)
                || (!string.IsNullOrEmpty(cabin) && Py.AsString(flight.GetProperty("cabin")) != cabin)
                || (refundable == true && !Py.IsTruthy(flight, "refundable"))
                || (preferredOnly && !Py.IsTruthy(flight, "preferred_vendor"))
                || (!string.IsNullOrEmpty(departAfterHhmm)
                    && PyText.Compare(flight.GetProperty("departure").GetString()!.Replace(":", "", StringComparison.Ordinal), departAfterHhmm) < 0))
            {
                continue;
            }

            results.Append(Py.ToObject(flight));
        }

        return results;
    }

    /// <summary>Returns matching hotels. Step-free access never counts as wheelchair access.</summary>
    public JsonArray SearchHotels(
        string? city,
        bool wheelchair = false,
        bool quiet = false,
        bool lateCheckin = false,
        double? maxNightlyTotal = null,
        bool stepFree = false)
    {
        var results = new JsonArray();
        foreach (var hotel in _store.Hotels)
        {
            if (!SamePlace(hotel.GetProperty("city"), city))
            {
                continue;
            }

            var amenities = Amenities(hotel);
            if ((wheelchair && !(Py.IsTruthy(hotel, "wheelchair_accessible") || amenities.Contains("wheelchair_accessible")))
                || (stepFree && !amenities.Contains("step_free"))
                || (quiet && !amenities.Contains("quiet_room"))
                || (lateCheckin && !amenities.Contains("late_checkin")))
            {
                continue;
            }

            if (maxNightlyTotal is { } maximum
                && PyNumber.From(hotel.GetProperty("nightly_rate")) + Py.GetNumber(hotel, "taxes_fees_nightly", 0) > PyNumber.Float(maximum))
            {
                continue;
            }

            results.Append(Py.ToObject(hotel));
        }

        return results;
    }

    /// <summary>Returns matching rental cars.</summary>
    public JsonArray SearchCarRentals(string? city, string? vehicleClass = null, bool? automatic = null, bool handControls = false)
    {
        var results = new JsonArray();
        foreach (var car in _store.Cars)
        {
            if (!SamePlace(car.GetProperty("city"), city)
                || (!string.IsNullOrEmpty(vehicleClass) && Py.AsString(car.GetProperty("class")) != vehicleClass)
                || (automatic == true && !Py.IsTruthy(car, "automatic"))
                || (handControls && !Py.IsTruthy(car, "hand_controls_available")))
            {
                continue;
            }

            results.Append(Py.ToObject(car));
        }

        return results;
    }

    /// <summary>Returns flight, hotel, or car records by id; hotels include the nightly total with taxes and fees.</summary>
    public JsonArray LookupFixtures(IEnumerable<string> fixtureIds)
    {
        ArgumentNullException.ThrowIfNull(fixtureIds);
        var catalog = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in _store.Flights.Concat(_store.Hotels).Concat(_store.Cars))
        {
            if (Py.AsString(item.GetProperty("id")) is { } id)
            {
                catalog[id] = item;
            }
        }

        var results = new JsonArray();
        foreach (var fixtureId in fixtureIds)
        {
            ArgumentNullException.ThrowIfNull(fixtureId, nameof(fixtureIds));
            if (!catalog.TryGetValue(PyText.Upper(PyText.Strip(fixtureId)), out var item))
            {
                results.Append(new JsonObject { ["id"] = fixtureId, ["error"] = "Unknown fixture id" });
            }
            else if (Py.TryGet(item, "nightly_rate", out var nightlyRate))
            {
                var hotel = Py.ToObject(item);
                hotel["nightly_total"] = (PyNumber.From(nightlyRate) + Py.GetNumber(item, "taxes_fees_nightly", 0)).ToNode();
                results.Append(hotel);
            }
            else
            {
                results.Append(Py.ToObject(item));
            }
        }

        return results;
    }

    /// <summary>Fuzzy-matches a user-provided city name or code to a fixture city.</summary>
    public JsonObject? ResolveCity(string? cityHint)
    {
        var hint = PyText.Lower(PyText.Strip(cityHint ?? ""));
        foreach (var city in _store.Cities)
        {
            if (PyText.Lower(city.GetProperty("code").GetString()!) == hint || PyText.Lower(city.GetProperty("name").GetString()!) == hint)
            {
                return Py.ToObject(city);
            }
        }

        foreach (var city in _store.Cities)
        {
            if (PyText.Lower(city.GetProperty("name").GetString()!).Contains(hint, StringComparison.Ordinal))
            {
                return Py.ToObject(city);
            }
        }

        return null;
    }

    private bool SamePlace(JsonElement fixtureValue, string? requested) =>
        string.IsNullOrEmpty(requested) || PlaceCode(fixtureValue.GetString()) == PlaceCode(requested);

    private static HashSet<string> Amenities(JsonElement hotel)
    {
        var amenities = new HashSet<string>(StringComparer.Ordinal);
        if (Py.TryGet(hotel, "amenities", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var amenity in list.EnumerateArray())
            {
                if (Py.AsString(amenity) is { } name)
                {
                    amenities.Add(name);
                }
            }
        }

        return amenities;
    }
}
