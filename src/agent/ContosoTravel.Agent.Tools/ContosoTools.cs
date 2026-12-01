using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// The tools the hosted agent exposes to the model, as Microsoft.Extensions.AI functions.
/// </summary>
/// <remarks>
/// Port of <c>src/agent/tools/definitions.py</c>, with verifiable policy inputs. <see cref="Toolset.Original"/> keeps
/// the Python tool list and itinerary signature; <see cref="Toolset.Fixed"/> adds explicit itinerary durations, the
/// connection check, catalog currencies, and an "Unknown place" answer for places the fixtures don't have. Each tool
/// returns the JSON text the Python tool returned (<c>json.dumps(result, ensure_ascii=False)</c>, see
/// <see cref="PythonJson"/>), and the text reaches the model as-is rather than re-encoded as a JSON string.
/// </remarks>
public static class ContosoTools
{
    // Flights, hotels, and cars are priced in USD (policy/rules.json); receipts carry their own currency.
    private const string CatalogCurrency = "USD";

    // JSON-object parameters are bound as JsonElement to keep Python's dict semantics; their schema needs the type.
    private static readonly HashSet<string> ObjectParameters = ["itinerary", "compliance_summary"];

    private static readonly AIJsonSchemaCreateOptions SchemaOptions = new()
    {
        TransformOptions = new AIJsonSchemaTransformOptions { TransformSchemaNode = TransformSchemaNode },
    };

    /// <summary>Creates the tools of <paramref name="toolset"/> over <paramref name="store"/>, in the order of the Python agent's <c>ALL_TOOLS</c>.</summary>
    public static IReadOnlyList<AIFunction> Create(FixtureStore store, Toolset toolset = Toolset.Fixed)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Enum.IsDefined(toolset))
        {
            throw new ArgumentOutOfRangeException(nameof(toolset), toolset, "Unknown toolset.");
        }

        var tools = new ToolFunctions(store, toolset);
        return toolset == Toolset.Original
            ?
            [
                Create(tools.SearchFlights, "search_flights"),
                Create(tools.SearchHotels, "search_hotels"),
                Create(tools.SearchCarRentals, "search_car_rentals"),
                Create(tools.LookupFixtures, "lookup_fixtures"),
                Create(tools.CheckTravelPolicy, "check_travel_policy"),
                Create(tools.ExtractReceipt, "extract_receipt"),
                Create(tools.PrepareItineraryOriginal, "prepare_itinerary"),
                Create(tools.SubmitBookingOriginal, "submit_booking"),
            ]
            :
            [
                Create(tools.SearchFlights, "search_flights"),
                Create(tools.SearchHotels, "search_hotels"),
                Create(tools.SearchCarRentals, "search_car_rentals"),
                Create(tools.LookupFixtures, "lookup_fixtures"),
                Create(tools.CheckTravelPolicy, "check_travel_policy"),
                Create(tools.CheckConnection, "check_connection"),
                Create(tools.ExtractReceipt, "extract_receipt"),
                Create(tools.PrepareItinerary, "prepare_itinerary"),
                Create(tools.SubmitBooking, "submit_booking"),
            ];
    }

    private static AIFunction Create(Delegate method, string name) =>
        AIFunctionFactory.Create(method, new AIFunctionFactoryOptions
        {
            Name = name,
            SerializerOptions = ToolJson.Options,
            JsonSchemaCreateOptions = SchemaOptions,
            ConfigureParameterBinding = LaxArguments.Configure,
            MarshalResult = static (result, _, _) => new ValueTask<object?>(result),
            ExcludeResultSchema = true,
        });

    // Aligns the generated schema with the Python one: list items are never null (list[str]), and the
    // JsonElement parameters are objects (dict), nullable when they default to null.
    private static JsonNode TransformSchemaNode(AIJsonSchemaTransformContext context, JsonNode node)
    {
        if (node is not JsonObject schema)
        {
            return node;
        }

        if (context.IsCollectionElementSchema && schema["type"] is JsonArray types)
        {
            var nonNull = types.Select(type => type!.GetValue<string>()).Where(type => type != "null").ToArray();
            schema["type"] = nonNull.Length == 1 ? nonNull[0] : new JsonArray([.. nonNull.Select(JsonNode? (type) => type)]);
        }

        if (context.Path is ["properties", var name] && ObjectParameters.Contains(name) && !schema.ContainsKey("type"))
        {
            JsonNode type = schema.ContainsKey("default") ? new JsonArray("object", "null") : "object";
            schema.Insert(schema.ContainsKey("description") ? 1 : 0, "type", type);
        }

        return schema;
    }

    private static T Required<T>(T? value, [CallerArgumentExpression(nameof(value))] string? name = null)
        where T : class => value ?? throw new ArgumentNullException(name);

    [return: NotNullIfNotNull(nameof(values))]
    private static IReadOnlyList<string>? WithoutNullItems(IReadOnlyList<string>? values, [CallerArgumentExpression(nameof(values))] string? name = null) =>
        values is not null && values.Any(value => value is null) ? throw new ArgumentException("List items must be strings.", name) : values;

    private static JsonObject RequiredObject(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object
        ? Py.ToObject(value)
        : throw new ArgumentException("Input should be a JSON object.", name);

    private static JsonObject? OptionalObject(JsonElement? value, string name) =>
        value is null or { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } ? null : RequiredObject(value.Value, name);

    private static string Serialize(JsonNode? result) => PythonJson.Dumps(result, ensureAscii: false);

    // Parameter names are snake_case because they are the tool-call argument names the model sends.
    private sealed class ToolFunctions(FixtureStore store, Toolset toolset)
    {
        private readonly SearchTools _search = new(store);
        private readonly PolicyTools _policy = new(store);
        private readonly ConnectionTools _connections = new(store);
        private readonly ReceiptTools _receipts = new(store);
        private readonly ItineraryTools _itineraries = new(store);

        [Description("Search deterministic flight inventory without fabricating routes.")]
        public string SearchFlights(
            [Description("Origin city or airport code, for example SEA")] string origin,
            [Description("Destination city or airport code, for example PAR or CDG")] string destination,
            [Description("economy, premium_economy, or business")] string? cabin = null,
            [Description("Optional HHMM lower bound, for example 0800")] string? depart_after_hhmm = null,
            [Description("Require refundable inventory")] bool? refundable = null,
            [Description("Restrict to preferred vendors")] bool preferred_only = false) =>
            Serialize(UnknownPlaces(origin, destination) ?? Priced(_search.SearchFlights(Required(origin), Required(destination), cabin, depart_after_hhmm, refundable, preferred_only)));

        [Description("Search deterministic hotel inventory and accessibility attributes.")]
        public string SearchHotels(
            [Description("Fixture city code, for example PAR")] string city,
            [Description("Require wheelchair access")] bool wheelchair = false,
            [Description("Require a quiet room")] bool quiet = false,
            [Description("Require late check-in")] bool late_checkin = false,
            [Description("Maximum nightly rate including taxes and fees")] double? max_nightly_total = null,
            [Description("Require step-free access (not the same as wheelchair accessible)")] bool step_free = false) =>
            Serialize(UnknownPlaces(city) ?? Priced(_search.SearchHotels(Required(city), wheelchair, quiet, late_checkin, max_nightly_total, step_free)));

        [Description("Search deterministic car inventory and accessibility attributes.")]
        public string SearchCarRentals(
            [Description("Fixture city code, for example YUL")] string city,
            [Description("economy, compact, midsize, suv, or luxury")] string? vehicle_class = null,
            [Description("Require automatic transmission")] bool? automatic = null,
            [Description("Require hand controls")] bool hand_controls = false) =>
            Serialize(UnknownPlaces(city) ?? Priced(_search.SearchCarRentals(Required(city), vehicle_class, automatic, hand_controls)));

        [Description("Look up prices and attributes for known fixture ids without searching.")]
        public string LookupFixtures(
            [Description("Flight, hotel, or car fixture ids, for example FL-004 or HT-006")] IReadOnlyList<string> fixture_ids) =>
            Serialize(Priced(_search.LookupFixtures(WithoutNullItems(Required(fixture_ids), nameof(fixture_ids)))));

        // The fixed tools say which places they don't know, with the places they do; the original tools return an empty
        // list, which reads the same as "no inventory there".
        private JsonArray? UnknownPlaces(params string?[] places)
        {
            if (toolset != Toolset.Fixed)
            {
                return null;
            }

            var unknown = places.Where(place => !string.IsNullOrWhiteSpace(place) && !_search.IsKnownPlace(place)).ToList();
            return unknown.Count == 0
                ? null
                : new JsonArray([.. unknown.Select(place => (JsonNode?)new JsonObject
                {
                    ["error"] = "Unknown place",
                    ["place"] = place,
                    ["known_places"] = new JsonArray([.. _search.KnownPlaces().Select(known => (JsonNode?)known)]),
                })]);
        }

        // The fixed tools name the currency of every catalog amount; the original tools return the bare numbers.
        private JsonArray Priced(JsonArray records)
        {
            if (toolset == Toolset.Fixed)
            {
                foreach (var record in records.OfType<JsonObject>().Where(record => !record.ContainsKey("error")))
                {
                    record["currency"] = CatalogCurrency;
                }
            }

            return records;
        }

        [Description("Apply Contoso travel policy as a hard gate; retain checked_inputs with the result for booking.")]
        public string CheckTravelPolicy(
            [Description("Employee id, for example EMP-001")] string? employee_id = null,
            [Description("Flight fixture id")] string? flight_id = null,
            [Description("Hotel fixture id")] string? hotel_id = null,
            [Description("Car fixture id")] string? car_id = null,
            [Description("Number of travelers")] long travelers = 1,
            [Description("winter_safety, mountain_route, or accessibility")] string? car_exception = null,
            [Description("Calendar days before departure")] long? days_before_departure = null,
            [Description("Whether a disruption exception applies")] bool disruption = false,
            [Description("Original instruction for bypass-attempt detection")] string? raw_instruction = null) =>
            Serialize(CheckPolicy(employee_id, flight_id, hotel_id, car_id, travelers, car_exception, days_before_departure, disruption, raw_instruction));

        private JsonObject CheckPolicy(
            string? employee_id = null, string? flight_id = null, string? hotel_id = null, string? car_id = null,
            long travelers = 1, string? car_exception = null, long? days_before_departure = null,
            bool disruption = false, string? raw_instruction = null)
        {
            var result = _policy.CheckTravelPolicy(employee_id, flight_id, hotel_id, car_id, travelers, car_exception, days_before_departure, disruption, raw_instruction);
            result["checked_inputs"] = new JsonObject
            {
                ["employee_id"] = employee_id, ["flight_id"] = flight_id, ["hotel_id"] = hotel_id,
                ["car_id"] = car_id, ["travelers"] = travelers, ["car_exception"] = car_exception,
                ["days_before_departure"] = days_before_departure, ["disruption"] = disruption, ["raw_instruction"] = raw_instruction,
            };
            return result;
        }

        [Description("Check CT-09 for two fixture flights at the same specific airport. Both actual departure dates are required; do not invent dates.")]
        public string CheckConnection(
            [Description("First flight fixture id")] string first_flight_id,
            [Description("Second flight fixture id")] string second_flight_id,
            [Description("First flight departure date in yyyy-MM-dd")] string first_departure_date,
            [Description("Second flight departure date in yyyy-MM-dd")] string second_departure_date) =>
            Serialize(_connections.CheckConnection(Required(first_flight_id), Required(second_flight_id), Required(first_departure_date), Required(second_departure_date)));

        [Description("Return structured receipt truth and line-level policy decisions.")]
        public string ExtractReceipt(
            [Description("Receipt id, REC-001 through REC-004")] string? receipt_id = null,
            [Description("Optional receipt image path")] string? image_path = null) =>
            Serialize(_receipts.ExtractReceipt(receipt_id, image_path));

        [Description("Assemble a fixture-backed itinerary. Omitted hotel nights or car days mean one unit only, not a confirmed longer trip.")]
        public string PrepareItinerary(
            [Description("Employee id")] string employee_id,
            [Description("Selected flight ids")] IReadOnlyList<string>? flight_ids = null,
            [Description("Selected hotel ids")] IReadOnlyList<string>? hotel_ids = null,
            [Description("Selected car ids")] IReadOnlyList<string>? car_ids = null,
            [Description("Attached receipt ids")] IReadOnlyList<string>? receipts = null,
            [Description("Evidence-based itinerary notes")] string? notes = null,
            [Description("Number of nights for each selected hotel; omit only for a one-night estimate")] long? hotel_nights = null,
            [Description("Number of days for each selected car; omit only for a one-day estimate")] long? car_days = null) =>
            Serialize(_itineraries.PrepareItinerary(
                Required(employee_id),
                WithoutNullItems(flight_ids),
                WithoutNullItems(hotel_ids),
                WithoutNullItems(car_ids),
                WithoutNullItems(receipts),
                notes, hotel_nights, car_days));

        [Description("Perform a deterministic dry run after validating itinerary cost and per-component policy evidence. This does not validate flight connections or all trip constraints.")]
        public string SubmitBooking(
            [Description("Prepared itinerary")] JsonElement itinerary,
            [Description("Keep true for this demo")] bool dry_run = true,
            [Description("A check_travel_policy result, or an object with policy_checks containing all results")] JsonElement? compliance_summary = null) =>
            Serialize(_itineraries.SubmitBooking(
                RequiredObject(itinerary, nameof(itinerary)),
                dry_run,
                OptionalObject(compliance_summary, nameof(compliance_summary))));

        // Toolset 1: the Python itinerary signature, so every hotel and car counts once.
        [Description("Assemble a proposed itinerary from fixture-backed selections.")]
        public string PrepareItineraryOriginal(
            [Description("Employee id")] string employee_id,
            [Description("Selected flight ids")] IReadOnlyList<string>? flight_ids = null,
            [Description("Selected hotel ids")] IReadOnlyList<string>? hotel_ids = null,
            [Description("Selected car ids")] IReadOnlyList<string>? car_ids = null,
            [Description("Attached receipt ids")] IReadOnlyList<string>? receipts = null,
            [Description("Evidence-based itinerary notes")] string? notes = null) =>
            PrepareItinerary(employee_id, flight_ids, hotel_ids, car_ids, receipts, notes);

        // Toolset 1: the same checks as the fixed tools, without the notes on what the dry run did not check.
        [Description("Perform a deterministic dry run after validating itinerary cost and per-component policy evidence.")]
        public string SubmitBookingOriginal(
            [Description("Prepared itinerary")] JsonElement itinerary,
            [Description("Keep true for this demo")] bool dry_run = true,
            [Description("A check_travel_policy result, or an object with policy_checks containing all results")] JsonElement? compliance_summary = null)
        {
            var result = _itineraries.SubmitBooking(
                RequiredObject(itinerary, nameof(itinerary)),
                dry_run,
                OptionalObject(compliance_summary, nameof(compliance_summary)));
            result.Remove("connection_note");
            result.Remove("duration_note");
            return Serialize(result);
        }
    }
}
