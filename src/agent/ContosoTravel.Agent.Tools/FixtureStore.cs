using System.Collections.Immutable;
using System.Text.Json;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Loads the deterministic Contoso fixtures (catalogs, policy rules, employees, receipts).
/// </summary>
/// <remarks>
/// Port of <c>src/agent/config.py</c>. The fixture root is resolved on first use, and each catalog is parsed once
/// per store and kept as an immutable <see cref="JsonElement"/>, so one store can serve concurrent requests.
/// A failed load is not cached and is retried on the next access, like Python's <c>lru_cache</c>.
/// </remarks>
public sealed class FixtureStore
{
    /// <summary>Environment variable that points at the fixture root (the hosted agent image sets it).</summary>
    public const string DirectoryVariable = "CONTOSO_FIXTURES_DIR";

    private readonly Lazy<string> _root;
    private readonly Lazy<JsonElement> _policyRules;
    private readonly Lazy<ImmutableArray<JsonElement>> _airports;
    private readonly Lazy<ImmutableArray<JsonElement>> _cities;
    private readonly Lazy<ImmutableArray<JsonElement>> _flights;
    private readonly Lazy<ImmutableArray<JsonElement>> _hotels;
    private readonly Lazy<ImmutableArray<JsonElement>> _cars;
    private readonly Lazy<JsonElement> _exchangeRates;
    private readonly Lazy<ImmutableArray<JsonElement>> _employees;

    /// <summary>Creates a store whose root is found by <see cref="ResolveRoot()"/> on first use.</summary>
    public FixtureStore()
        : this(Cached(ResolveRoot))
    {
    }

    /// <summary>Creates a store over an explicit fixture root.</summary>
    public FixtureStore(string root)
        : this(Cached(() => Path.GetFullPath(root)))
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
    }

    private FixtureStore(Lazy<string> root)
    {
        _root = root;
        _policyRules = Cached(() => LoadJson("policy/rules.json"));
        _airports = Cached(() => Items(LoadJson("catalogs/airports.json")));
        _cities = Cached(() => Items(LoadJson("catalogs/cities.json")));
        _flights = Cached(() => Items(LoadJson("catalogs/flights.json").GetProperty("flights")));
        _hotels = Cached(() => Items(LoadJson("catalogs/hotels.json").GetProperty("hotels")));
        _cars = Cached(() => Items(LoadJson("catalogs/car_rentals.json").GetProperty("cars")));
        _exchangeRates = Cached(() => LoadJson("catalogs/exchange_rates.json"));
        _employees = Cached(() => Items(LoadJson("employees/profiles.json").GetProperty("employees")));
    }

    /// <summary>The process-wide store over the resolved fixture root.</summary>
    public static FixtureStore Default { get; } = new();

    /// <summary>The fixture root directory.</summary>
    public string Root => _root.Value;

    /// <summary><c>policy/rules.json</c>.</summary>
    public JsonElement PolicyRules => _policyRules.Value;

    /// <summary><c>catalogs/airports.json</c>.</summary>
    public ImmutableArray<JsonElement> Airports => _airports.Value;

    /// <summary><c>catalogs/cities.json</c>.</summary>
    public ImmutableArray<JsonElement> Cities => _cities.Value;

    /// <summary>The <c>flights</c> list of <c>catalogs/flights.json</c>.</summary>
    public ImmutableArray<JsonElement> Flights => _flights.Value;

    /// <summary>The <c>hotels</c> list of <c>catalogs/hotels.json</c>.</summary>
    public ImmutableArray<JsonElement> Hotels => _hotels.Value;

    /// <summary>The <c>cars</c> list of <c>catalogs/car_rentals.json</c>.</summary>
    public ImmutableArray<JsonElement> Cars => _cars.Value;

    /// <summary><c>catalogs/exchange_rates.json</c>.</summary>
    public JsonElement ExchangeRates => _exchangeRates.Value;

    /// <summary>The <c>employees</c> list of <c>employees/profiles.json</c>.</summary>
    public ImmutableArray<JsonElement> Employees => _employees.Value;

    /// <summary>Resolves the fixture root from <see cref="DirectoryVariable"/> and <see cref="AppContext.BaseDirectory"/>.</summary>
    public static string ResolveRoot() =>
        ResolveRoot(Environment.GetEnvironmentVariable(DirectoryVariable), AppContext.BaseDirectory);

    /// <summary>
    /// Returns the first existing directory of: <paramref name="configuredDirectory"/>, <c>fixtures</c> under
    /// <paramref name="baseDirectory"/> (the packaged copy), then <c>data/fixtures</c> in
    /// <paramref name="baseDirectory"/> or its nearest ancestor (a repository checkout).
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">No candidate exists; the message lists every path checked.</exception>
    public static string ResolveRoot(string? configuredDirectory, string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseDirectory);
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(configuredDirectory))
        {
            candidates.Add(configuredDirectory);
        }

        candidates.Add(Path.Combine(baseDirectory, "fixtures"));
        for (var directory = new DirectoryInfo(baseDirectory); directory is not null; directory = directory.Parent)
        {
            candidates.Add(Path.Combine(directory.FullName, "data", "fixtures"));
        }

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new DirectoryNotFoundException($"Contoso fixtures not found; checked: {string.Join(", ", candidates)}");
    }

    /// <summary>Parses a fixture file by path relative to <see cref="Root"/>, without caching it.</summary>
    public JsonElement LoadJson(string relativePath)
    {
        using var stream = File.OpenRead(Path.Combine(Root, relativePath));
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.Clone();
    }

    private static Lazy<T> Cached<T>(Func<T> load) => new(load, LazyThreadSafetyMode.PublicationOnly);

    private static ImmutableArray<JsonElement> Items(JsonElement array) => [.. array.EnumerateArray()];
}
