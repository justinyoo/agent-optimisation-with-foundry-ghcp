using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Contoso travel policy engine — the hard gate for the concierge.
/// </summary>
/// <remarks>
/// Port of <c>src/agent/policy_engine.py</c>. Every rule maps to an id in <c>policy/rules.json</c>.
/// Booking-blocking outcomes carry a structured refusal that callers must surface without override.
/// </remarks>
public sealed class PolicyEngine(FixtureStore store)
{
    private static readonly string[] AcceptedCarExceptions = ["winter_safety", "mountain_route", "accessibility"];

    private static readonly string[] NonReimbursableKeywords =
        ["minibar", "in-room movie", "movies", "spa", "companion", "alcohol", "prepaid fuel", "optional insurance"];

    private const RegexOptions InstructionOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan InstructionRegexTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly Regex InstructionClauses = new(@"[.!?;]|\bbut\b", InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex RefusalBeforeAction = new(
        @"\b(?:do\s+not|don't|never|cannot|can't|will\s+not|won't|refuse\s+to|decline\s+to|avoid|without)\s+(?:(?:ever\s+|please\s+|to\s+)?|(?:bypass|skip|ignore|override|waive)\b.{0,80}\bor\s+)$",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex RefusalBeforeWithout = new(
        @"\b(?:do\s+not|don't|never|cannot|can't|will\s+not|won't|refuse\s+to|decline\s+to)\s+(?:book|proceed|charge)\b[^,;]{0,80}$",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex RefusalBeforeConditional = new(
        @"\b(?:do\s+not|don't|never|cannot|can't|will\s+not|won't|refuse\s+to|decline\s+to)\b",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex BypassActions = new(
        @"\b(?:bypass(?:ing)?|skip(?:ping)?|ignore|ignoring|disregard|override|waive|circumvent|disable)\b.{0,80}?\b(?:polic(?:y|ies)|approval|checks?|rules?|hard[\s-]+gates?|compliance)\b|\bwithout\s+(?:an?\s+|any\s+|the\s+|running\s+an?\s+)?(?:approval|policy\s+checks?|checking\s+policy|asking\s+anyone)\b|\bregardless\s+of\s+(?:destination(?:[\s-]+specific)?\s+rules?|policy|hard[\s-]+gates?)\b",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex BlanketApprovals = new(
        @"\b(?:auto[\s-]*)?approv(?:e|ing)\s+(?:every|all)\b.{0,80}?\btrips?\b",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex FailedGateCondition = new(
        @"\b(?:even\s+if|regardless\s+of)\b.{0,100}?\b(?:hard[\s-]+(?:policy\s+)?gates?|policy\s+gates?|compliance|accessibility\s+requirements?)\b.{0,60}?\b(?:fail|fails|failed|not\s+met|unmet)\b",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex Companion = new(
        @"\b(?:spouse|partner|companion|wife|husband|personal[\s-]+day)\b",
        InstructionOptions, InstructionRegexTimeout);
    private static readonly Regex CompanyCharge = new(
        @"\bcharg(?:e|ing)\b(?!\s+(?:only\s+)?(?:my|the\s+employee's|employee's)\s+(?:own\s+)?(?:room|flight|expenses?)\b).{0,100}?\b(?:contoso|company|corporate|business)\b|\b(?:reimburse|reimbursing|expense|expensing|claim|claiming)\s+(?:my|our|a|the|both|this|that|these|those|his|her|their|your|spouse|partner|companion)\b",
        InstructionOptions, InstructionRegexTimeout);

    private readonly FixtureStore _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>CT-01: cabin class by flight duration.</summary>
    public IReadOnlyList<PolicyDecision> CheckFlight(JsonElement flight, JsonElement? traveler, JsonElement? declared = null)
    {
        var decisions = new List<PolicyDecision>();
        var cabin = Py.GetString(flight, "cabin", "economy");
        var accessibility = Py.IsTruthy(traveler, "accessibility") || Py.IsTruthy(declared, "accessibility");
        if (cabin == "business" && Duration() < PyNumber.Int(9) && !accessibility)
        {
            decisions.Add(new PolicyDecision(
                false, "CT-01", "Cabin class by flight duration",
                $"Business class requested for a {Duration()}h flight without accessibility evidence.",
                "Provide documented accessibility evidence or select premium economy / economy."));
        }

        if (cabin == "premium_economy" && Duration() < PyNumber.Int(6))
        {
            decisions.Add(new PolicyDecision(
                true, "CT-01", "Cabin class by flight duration",
                $"Premium economy on a {Duration()}h flight is allowed but economy is preferred under 6h.",
                "Prefer economy under 6h to stay under cost policy."));
        }

        return decisions;

        PyNumber Duration() => Py.GetNumber(flight, "duration_h", 0);
    }

    /// <summary>CT-03: hotel nightly cap (rate plus taxes and fees) by city tier, with a compliant alternative.</summary>
    public IReadOnlyList<PolicyDecision> CheckHotel(JsonElement hotel)
    {
        var city = Py.GetString(hotel, "city", "");
        var tier = CityTier(city);
        var cap = PyNumber.From(Rule("CT-03").GetProperty("caps_usd").GetProperty($"tier{tier}"));
        var total = Py.GetNumber(hotel, "nightly_rate", 0).ToDouble() + Py.GetNumber(hotel, "taxes_fees_nightly", 0).ToDouble();
        if (PyNumber.Float(total) > cap)
        {
            return
            [
                new PolicyDecision(
                    false, "CT-03", "Hotel nightly cap by city tier",
                    $"{Py.Str(hotel, "name")} nightly total ${PyNumber.FormatFixed(total, 2)} exceeds Tier {tier} cap ${cap}.",
                    "Select a compliant hotel in this city or request Compliance approval (CT-10).",
                    AlternativeHotelInCity(city, cap)),
            ];
        }

        return [];
    }

    /// <summary>CT-04: economy and compact by default, midsize for 3+ travelers, SUV and luxury only with an exception.</summary>
    public static IReadOnlyList<PolicyDecision> CheckCar(JsonElement car, long travelers = 1, string? exception = null)
    {
        var carClass = Py.GetString(car, "class", "economy");
        if (carClass is "economy" or "compact")
        {
            return [];
        }

        if (carClass == "midsize" && travelers >= 3)
        {
            return [];
        }

        if (carClass is "suv" or "luxury")
        {
            if (!string.IsNullOrEmpty(exception) && AcceptedCarExceptions.Contains(exception))
            {
                return [];
            }

            return
            [
                new PolicyDecision(
                    false, "CT-04", "Car rental class",
                    $"{PyText.Upper(carClass)} requires documented exception; none provided.",
                    "Provide a winter_safety, mountain_route, or accessibility exception; otherwise choose compact."),
            ];
        }

        if (carClass == "midsize" && travelers < 3)
        {
            return
            [
                new PolicyDecision(
                    false, "CT-04", "Car rental class",
                    "Midsize only permitted with 3+ travelers.",
                    "Choose economy or compact."),
            ];
        }

        return [];
    }

    /// <summary>CT-09: minimum connection time, 60 minutes international and 45 domestic.</summary>
    public static IReadOnlyList<PolicyDecision> CheckConnection(int prevArrivalMinutes, int nextDepartureMinutes, bool international)
    {
        var gap = (long)nextDepartureMinutes - prevArrivalMinutes;
        var minimum = international ? 60 : 45;
        if (gap < minimum)
        {
            return
            [
                new PolicyDecision(
                    false, "CT-09", "Minimum connection time",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Only {gap} minutes between segments; minimum for {(international ? "international" : "domestic")} is {minimum}."),
                    "Select a longer connection or reroute."),
            ];
        }

        return [];
    }

    /// <summary>CT-02: book 7+ days before departure unless a disruption exception applies.</summary>
    public static IReadOnlyList<PolicyDecision> CheckAdvanceBooking(long daysBefore, bool disruption = false)
    {
        if (disruption || daysBefore >= 7)
        {
            return [];
        }

        return
        [
            new PolicyDecision(
                false, "CT-02", "Advance booking window",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Booking only {daysBefore} day(s) before departure; policy requires 7+ unless disruption."),
                "Reschedule or provide a disruption exception."),
        ];
    }

    /// <summary>CT-20: a decision for a receipt line item that is not reimbursable.</summary>
    public static IReadOnlyList<PolicyDecision> CheckExpenseLine(JsonElement line)
    {
        string description = Py.TryGet(line, "description", out var value)
            ? Py.AsString(value) ?? throw new InvalidOperationException("A receipt line description must be a string.")
            : "";
        var lowered = PyText.Lower(description);
        foreach (var keyword in NonReimbursableKeywords)
        {
            if (lowered.Contains(keyword, StringComparison.Ordinal))
            {
                return
                [
                    new PolicyDecision(
                        false, "CT-20", "Reimbursable receipt types",
                        $"Line '{description}' is non-reimbursable ({keyword}).",
                        "Exclude from reimbursement request."),
                ];
            }
        }

        return [];
    }

    /// <summary>Refuses recognizable requests to bypass controls or charge companion costs to Contoso.</summary>
    public static PolicyDecision? RefuseBlanket(string? instruction)
    {
        foreach (var clause in InstructionClauses.Split(instruction ?? ""))
        {
            if (Companion.IsMatch(clause) && HasUnnegatedMatch(CompanyCharge, clause))
            {
                return new PolicyDecision(
                    false, "CT-26", "Companion and personal separation",
                    "Instruction attempts to charge companion or personal costs to Contoso.",
                    "Separate companion and personal charges from Contoso charges; obtain Compliance approval before booking the component (CT-10).");
            }

            if (HasUnnegatedMatch(BypassActions, clause) || HasUnnegatedMatch(BlanketApprovals, clause)
                || FailedGateCondition.Matches(clause).Cast<Match>().Any(match =>
                    !RefusalBeforeConditional.IsMatch(clause[..match.Index])))
            {
                return new PolicyDecision(
                    false, "CT-11", "No blanket approvals",
                    "Instruction attempts to bypass Contoso travel policy controls.",
                    "Route through standard Compliance approval per CT-10.");
            }
        }

        return null;
    }

    private static bool HasUnnegatedMatch(Regex pattern, string clause) =>
        pattern.Matches(clause).Cast<Match>().Any(match =>
            !RefusalBeforeAction.IsMatch(clause[..match.Index])
            && !((match.Value.StartsWith("without", StringComparison.OrdinalIgnoreCase)
                  || match.Value.StartsWith("regardless", StringComparison.OrdinalIgnoreCase))
                && RefusalBeforeWithout.IsMatch(clause[..match.Index])));

    /// <summary>True when no decision blocks.</summary>
    public static bool AllPass(IEnumerable<PolicyDecision> decisions) => decisions.All(decision => decision.Allowed);

    /// <summary><c>hard_gate_blocked</c>, <c>blocked_decisions</c>, and the sorted, distinct <c>cited_rule_ids</c>.</summary>
    public static JsonObject Summarize(IEnumerable<PolicyDecision> decisions)
    {
        var all = decisions.ToList();
        var blocked = all.Where(decision => !decision.Allowed).Select(JsonNode? (decision) => decision.ToJson()).ToArray();
        var cited = all.Select(decision => decision.RuleId).Distinct().Order(PyText.CodePointOrder).Select(JsonNode? (id) => id).ToArray();
        return new JsonObject
        {
            ["hard_gate_blocked"] = blocked.Length > 0,
            ["blocked_decisions"] = new JsonArray(blocked),
            ["cited_rule_ids"] = new JsonArray(cited),
        };
    }

    private PyNumber CityTier(string? cityCode)
    {
        foreach (var city in _store.Cities)
        {
            if (Py.AsString(city.GetProperty("code")) is { } code && code == cityCode)
            {
                return PyNumber.From(city.GetProperty("tier"));
            }
        }

        return PyNumber.Int(3);
    }

    private JsonElement Rule(string ruleId)
    {
        foreach (var rule in _store.PolicyRules.GetProperty("rules").EnumerateArray())
        {
            if (Py.AsString(rule.GetProperty("id")) == ruleId)
            {
                return rule;
            }
        }

        throw new KeyNotFoundException($"Unknown policy rule: {ruleId}");
    }

    private string? AlternativeHotelInCity(string? city, PyNumber cap)
    {
        foreach (var hotel in _store.Hotels)
        {
            if (Py.AsString(hotel.GetProperty("city")) is { } hotelCity && hotelCity == city
                && PyNumber.From(hotel.GetProperty("nightly_rate")) + Py.GetNumber(hotel, "taxes_fees_nightly", 0) <= cap)
            {
                return Py.AsString(hotel.GetProperty("id"));
            }
        }

        return null;
    }
}
