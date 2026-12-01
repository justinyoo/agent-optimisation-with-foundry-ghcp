using System.Globalization;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>Checks a connection between two fixture flights using explicitly supplied travel dates.</summary>
public sealed class ConnectionTools(FixtureStore store)
{
    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Checks CT-09 without inferring travel dates, airports, or countries.</summary>
    public JsonObject CheckConnection(string firstFlightId, string secondFlightId, string firstDepartureDate, string secondDepartureDate)
    {
        var first = Py.FindById(_store.Flights, firstFlightId);
        var second = Py.FindById(_store.Flights, secondFlightId);
        if (first is null || second is null)
        {
            return Invalid("Both flight IDs must identify fixture flights.");
        }

        if (!DateOnly.TryParseExact(firstDepartureDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var firstDate)
            || !DateOnly.TryParseExact(secondDepartureDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var secondDate))
        {
            return Invalid("Both departure dates must be supplied in yyyy-MM-dd format.");
        }

        var firstOrigin = Py.GetString(first.Value, "origin", "") ?? "";
        var connectionAirport = Py.GetString(first.Value, "dest", "") ?? "";
        var secondOrigin = Py.GetString(second.Value, "origin", "") ?? "";
        var secondDestination = Py.GetString(second.Value, "dest", "") ?? "";
        if (!string.Equals(connectionAirport, secondOrigin, StringComparison.OrdinalIgnoreCase))
        {
            return Invalid("The first arrival and second departure must use the same fixture airport.");
        }

        var originCountry = Country(firstOrigin);
        var connectionCountry = Country(connectionAirport);
        var destinationCountry = Country(secondDestination);
        if (string.IsNullOrEmpty(originCountry) || string.IsNullOrEmpty(connectionCountry) || string.IsNullOrEmpty(destinationCountry))
        {
            return Invalid("The fixture does not establish the country of every airport or city.");
        }

        if (!_store.Airports.Any(airport => string.Equals(Py.GetString(airport, "iata", ""), connectionAirport, StringComparison.OrdinalIgnoreCase)))
        {
            return Invalid("The fixture does not identify a specific connection airport.");
        }

        var arrival = Py.GetString(first.Value, "arrival", "") ?? "";
        var parts = arrival.Split('+');
        if (parts.Length is < 1 or > 2
            || !TimeOnly.TryParseExact(parts[0], "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var arrivalTime)
            || !TimeOnly.TryParseExact(Py.GetString(second.Value, "departure", ""), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var departureTime)
            || (parts.Length == 2 && (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var offset) || offset != 1)))
        {
            return Invalid("The fixture does not provide usable local flight times.");
        }

        if (parts.Length == 2 && firstDate == DateOnly.MaxValue)
        {
            return Invalid("The first arrival date is outside the supported calendar.");
        }

        var arrivalDate = parts.Length == 2 ? firstDate.AddDays(1) : firstDate;
        var arrivalAt = arrivalDate.ToDateTime(arrivalTime);
        var departureAt = secondDate.ToDateTime(departureTime);
        var gap = (long)(departureAt - arrivalAt).TotalMinutes;
        var international = !string.Equals(originCountry, connectionCountry, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(connectionCountry, destinationCountry, StringComparison.OrdinalIgnoreCase);
        var decisions = PolicyEngine.CheckConnection(0, (int)Math.Clamp(gap, int.MinValue, int.MaxValue), international);
        var blocked = decisions.Count > 0;
        var result = PolicyEngine.Summarize(decisions);
        result["status"] = blocked ? "blocked" : "allowed";
        result["checked_rule_id"] = "CT-09";
        result["connection_airport"] = connectionAirport;
        result["first_flight_id"] = firstFlightId;
        result["second_flight_id"] = secondFlightId;
        result["arrival_date"] = arrivalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        result["arrival_time"] = arrivalTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        result["departure_date"] = secondDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        result["departure_time"] = departureTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        result["connection_minutes"] = gap;
        result["minimum_minutes"] = international ? 60 : 45;
        result["decisions"] = new JsonArray([.. decisions.Select(JsonNode? (decision) => decision.ToJson())]);
        result["errors"] = new JsonArray();
        return result;
    }

    private string? Country(string code)
    {
        foreach (var airport in _store.Airports)
        {
            if (string.Equals(Py.GetString(airport, "iata", ""), code, StringComparison.OrdinalIgnoreCase))
            {
                return Py.GetString(airport, "country", "");
            }
        }

        foreach (var city in _store.Cities)
        {
            if (string.Equals(Py.GetString(city, "code", ""), code, StringComparison.OrdinalIgnoreCase))
            {
                return Py.GetString(city, "country", "");
            }
        }

        return null;
    }

    private static JsonObject Invalid(string error) => new()
    {
        ["status"] = "invalid",
        ["hard_gate_blocked"] = true,
        ["blocked_decisions"] = new JsonArray(),
        ["cited_rule_ids"] = new JsonArray(),
        ["errors"] = new JsonArray(error),
    };
}
