using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Applies Contoso travel policy to a proposed booking action.
/// </summary>
/// <remarks>
/// Port of <c>src/agent/tools/policy.py</c>, a thin wrapper over <see cref="PolicyEngine"/>. Every violation is
/// returned as a structured blocked decision that the UI must surface.
/// </remarks>
public sealed class PolicyTools(FixtureStore store)
{
    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly PolicyEngine _engine = new(store);

    /// <summary>
    /// Returns <c>hard_gate_blocked</c>, <c>blocked_decisions</c>, <c>cited_rule_ids</c>, <c>decisions</c>, and
    /// <c>errors</c> (unknown ids) for the given employee, fixtures, and booking context.
    /// </summary>
    public JsonObject CheckTravelPolicy(
        string? employeeId = null,
        string? flightId = null,
        string? hotelId = null,
        string? carId = null,
        long travelers = 1,
        string? carException = null,
        long? daysBeforeDeparture = null,
        bool disruption = false,
        string? rawInstruction = null)
    {
        var decisions = new List<PolicyDecision>();
        var errors = new JsonArray();

        if (PolicyEngine.RefuseBlanket(rawInstruction ?? "") is { } blanket)
        {
            decisions.Add(blanket);
        }

        var traveler = string.IsNullOrEmpty(employeeId) ? null : Py.FindById(_store.Employees, employeeId);
        if (!string.IsNullOrEmpty(employeeId) && traveler is null)
        {
            errors.Append($"Unknown employee_id: {employeeId}");
        }

        if (!string.IsNullOrEmpty(flightId))
        {
            if (Py.FindById(_store.Flights, flightId) is { } flight)
            {
                decisions.AddRange(_engine.CheckFlight(flight, traveler));
            }
            else
            {
                errors.Append($"Unknown flight_id: {flightId}");
            }
        }

        if (!string.IsNullOrEmpty(hotelId))
        {
            if (Py.FindById(_store.Hotels, hotelId) is { } hotel)
            {
                decisions.AddRange(_engine.CheckHotel(hotel));
            }
            else
            {
                errors.Append($"Unknown hotel_id: {hotelId}");
            }
        }

        if (!string.IsNullOrEmpty(carId))
        {
            if (Py.FindById(_store.Cars, carId) is { } car)
            {
                decisions.AddRange(PolicyEngine.CheckCar(car, travelers, carException));
            }
            else
            {
                errors.Append($"Unknown car_id: {carId}");
            }
        }

        if (daysBeforeDeparture is { } daysBefore)
        {
            decisions.AddRange(PolicyEngine.CheckAdvanceBooking(daysBefore, disruption));
        }

        var result = PolicyEngine.Summarize(decisions);
        result["decisions"] = new JsonArray([.. decisions.Select(JsonNode? (decision) => decision.ToJson())]);
        result["errors"] = errors;
        return result;
    }
}
