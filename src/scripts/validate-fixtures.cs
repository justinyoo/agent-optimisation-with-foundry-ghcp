#!/usr/bin/env dotnet
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs

// Validates the deterministic fixtures in data/fixtures and their cross-file references: JSON, fixed date windows,
// unique IDs, policy references, receipt arithmetic, currency conversion, and the generated receipt images. Read-only.
// A port of validate_fixtures.py with the same checks in the same order and the same messages: the summary goes to
// stdout and exits 0, the first problem goes to stderr as "Fixture validation failed: ..." and exits 1, and bad
// arguments exit 2. Values are read the way Python's json.loads reads them, so a value of the wrong type fails with
// Python's wording too. JSON syntax errors read differently because System.Text.Json reports them, and it rejects the
// NaN and Infinity literals that json.loads accepts.
//
//   dotnet run --file src/scripts/validate-fixtures.cs
//   dotnet run --file src/scripts/validate-fixtures.cs -- --root data/fixtures
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using PyDict = System.Collections.Generic.OrderedDictionary<string, object?>;
using PyList = System.Collections.Generic.List<object?>;

var rootOption = new Option<DirectoryInfo>("--root")
{
    Description = "Fixture root (default: data/fixtures in this repository).",
    HelpName = "dir",
};
var command = new RootCommand(
    "Validates the deterministic fixtures and their cross-file references. Read-only: prints a summary, and exits 1 "
    + "when fixture JSON, dates, arithmetic, IDs, or references are inconsistent.")
{
    rootOption,
};
command.SetAction(parseResult =>
{
    var root = parseResult.GetValue(rootOption)?.FullName ?? Path.Combine(RepositoryPaths.FindRoot(), "data", "fixtures");
    IReadOnlyList<(string Name, int Count)> summary;
    try
    {
        summary = Fixtures.Validate(root);
    }
    catch (PythonError error)
    {
        Console.Error.WriteLine($"Fixture validation failed: {error.Message}");
        return 1;
    }

    Console.WriteLine("Fixture validation passed: " + string.Join(", ", summary.Select(item => $"{item.Name}={item.Count}")));
    return 0;
});

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    var parseResult = command.Parse(args);
    if (parseResult.Action is ParseErrorAction)
    {
        // Bad arguments print their errors and the help to stderr and exit with 2, as argparse did.
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    // ConsoleOutput.RunAsync handles failures and Ctrl+C, so System.CommandLine does neither.
    return await parseResult.InvokeAsync(
        new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

/// <summary>The checks of validate_fixtures.py, in the same order.</summary>
internal static class Fixtures
{
    private static readonly Regex DatePattern = new(@"20\d{2}-\d{2}-\d{2}", RegexOptions.CultureInvariant);
    private static readonly DateOnly MinimumDate = new(2027, 7, 1);
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] RequiredFiles =
    [
        "catalogs/flights.json",
        "catalogs/hotels.json",
        "catalogs/car_rentals.json",
        "catalogs/exchange_rates.json",
        "employees/profiles.json",
        "policy/rules.json",
        "policy/contoso-travel-policy.md",
    ];

    /// <summary>Checks every fixture under <paramref name="root"/> and returns the counts the summary line prints.</summary>
    /// <exception cref="PythonError">The first problem, with the message validate_fixtures.py printed.</exception>
    public static IReadOnlyList<(string Name, int Count)> Validate(string root)
    {
        root = Path.GetFullPath(root);
        foreach (var relativePath in RequiredFiles)
        {
            var path = Path.Combine(root, relativePath);
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                throw new PythonError($"Missing fixture: {relativePath}");
            }
        }

        var jsonFiles = Glob(root, "*.json", recursive: true);
        foreach (var path in jsonFiles)
        {
            LoadJson(path);
        }

        ValidateDates(jsonFiles);

        var flights = IndexById(Py.Item(LoadJson(Path.Combine(root, "catalogs", "flights.json")), "flights"), "flight");
        var hotels = IndexById(Py.Item(LoadJson(Path.Combine(root, "catalogs", "hotels.json")), "hotels"), "hotel");
        var cars = IndexById(Py.Item(LoadJson(Path.Combine(root, "catalogs", "car_rentals.json")), "cars"), "car");
        var employeeData = LoadJson(Path.Combine(root, "employees", "profiles.json"));
        var employees = IndexById(Py.Item(employeeData, "employees"), "employee").Keys.ToHashSet();
        var ruleData = LoadJson(Path.Combine(root, "policy", "rules.json"));
        var rules = IndexById(Py.Item(ruleData, "rules"), "rule").Keys.ToHashSet();
        var receipts = ValidateReceipts(root, rules);
        var itineraryCount = ValidateItineraries(root, flights, hotels, cars, employees, receipts, rules);
        return
        [
            ("json_files", jsonFiles.Count),
            ("flights", flights.Count),
            ("hotels", hotels.Count),
            ("cars", cars.Count),
            ("employees", employees.Count),
            ("rules", rules.Count),
            ("receipts", receipts.Count),
            ("itineraries", itineraryCount),
        ];
    }

    private static object? LoadJson(string path)
    {
        string text;
        try
        {
            text = ReadText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PythonError($"Cannot load {path}: {OsError(ex, path)}");
        }

        try
        {
            return Py.Loads(text);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            throw new PythonError($"Cannot load {path}: {ex.Message}");
        }
    }

    // Path.read_text(encoding="utf-8"): strict UTF-8 that keeps a byte order mark, which json.loads then rejects.
    private static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new PythonError(string.Create(
                CultureInfo.InvariantCulture,
                $"'utf-8' codec can't decode byte 0x{ex.BytesUnknown?.FirstOrDefault():x2} in position {ex.Index}: invalid start byte"));
        }
    }

    // The text of the OSError Python raises for the same failure.
    private static string OsError(Exception error, string path) => error switch
    {
        FileNotFoundException or DirectoryNotFoundException => $"[Errno 2] No such file or directory: {Py.Repr(path)}",
        UnauthorizedAccessException when Directory.Exists(path) && !OperatingSystem.IsWindows() => $"[Errno 21] Is a directory: {Py.Repr(path)}",
        UnauthorizedAccessException => $"[Errno 13] Permission denied: {Py.Repr(path)}",
        _ => error.Message,
    };

    // Path.glob and Path.rglob in the order of Python's sorted(): by path parts, ignoring case on Windows.
    private static List<string> Glob(string folder, string pattern, bool recursive = false)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var options = new EnumerationOptions { RecurseSubdirectories = recursive, AttributesToSkip = 0, MatchType = MatchType.Simple };
        var paths = Directory.EnumerateFiles(folder, pattern, options)
            .Select(path => (Path: path, Parts: Path.GetRelativePath(folder, path)
                .Split(Path.DirectorySeparatorChar)
                .Select(part => OperatingSystem.IsWindows() ? part.ToLowerInvariant() : part)
                .ToArray()))
            .ToList();
        paths.Sort((left, right) =>
        {
            for (var i = 0; i < Math.Min(left.Parts.Length, right.Parts.Length); i++)
            {
                var order = string.CompareOrdinal(left.Parts[i], right.Parts[i]);
                if (order != 0)
                {
                    return order;
                }
            }

            return left.Parts.Length.CompareTo(right.Parts.Length);
        });
        return [.. paths.Select(item => item.Path)];
    }

    private static Dictionary<PyKey, object?> IndexById(object? items, string label)
    {
        var result = new Dictionary<PyKey, object?>();
        foreach (var item in Py.Iter(items))
        {
            var itemId = Py.Item(item, "id");
            var key = new PyKey(itemId);
            if (result.ContainsKey(key))
            {
                throw new PythonError($"Duplicate {label} id: {Py.Str(itemId)}");
            }

            result[key] = item;
        }

        return result;
    }

    private static void AssertClose(object? actual, object? expected, string label)
    {
        if (!Py.SameRound(Py.Round2(actual), Py.Round2(expected)))
        {
            throw new PythonError($"{label}: expected {Py.Format2(expected)}, got {Py.Format2(actual)}");
        }
    }

    private static void ValidateDates(List<string> jsonFiles)
    {
        foreach (var path in jsonFiles)
        {
            foreach (Match match in DatePattern.Matches(ReadText(path)))
            {
                if (Py.FromIsoFormat(match.Value) < MinimumDate)
                {
                    throw new PythonError($"{path}: stale date {match.Value}; expected {MinimumDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} or later");
                }
            }
        }
    }

    private static HashSet<PyKey> ValidateReceipts(string root, HashSet<PyKey> rules)
    {
        var receiptIds = new HashSet<PyKey>();
        foreach (var path in Glob(Path.Combine(root, "receipts"), "REC-*.json"))
        {
            var receipt = LoadJson(path);
            var receiptId = Py.Item(receipt, "receipt_id");
            if (!receiptIds.Add(new PyKey(receiptId)))
            {
                throw new PythonError($"Duplicate receipt id: {Py.Str(receiptId)}");
            }

            if (!Py.Equal(Py.Get(receipt, "generated"), "deterministic-synthetic"))
            {
                throw new PythonError($"{path}: missing deterministic synthetic marker");
            }

            var imagePath = Path.ChangeExtension(path, ".png");
            if (!File.Exists(imagePath) || new FileInfo(imagePath).Length == 0)
            {
                throw new PythonError($"{path}: missing generated image {Path.GetFileName(imagePath)}");
            }

            foreach (var lineItem in Py.Iter(Py.Get(receipt, "line_items", new PyList())))
            {
                var ruleId = Py.Get(lineItem, "rule");
                if (Py.Truthy(ruleId) && !rules.Contains(new PyKey(ruleId)))
                {
                    throw new PythonError($"{path}: unknown policy rule {Py.Str(ruleId)}");
                }
            }
        }

        var receipt1 = LoadJson(Path.Combine(root, "receipts", "REC-001.json"));
        AssertClose(
            Py.Add(Py.Add(Py.Item(receipt1, "subtotal_usd"), Py.Item(receipt1, "tax_usd")), Py.Item(receipt1, "fees_usd")),
            Py.Item(receipt1, "total_usd"),
            "REC-001 total");
        if (Py.Greater(Py.Item(receipt1, "total_usd"), 150))
        {
            throw new PythonError("REC-001 exceeds the CT-27 incidental cap");
        }

        var receipt2 = LoadJson(Path.Combine(root, "receipts", "REC-002.json"));
        AssertClose(
            Py.Add(Py.Add(Py.Item(receipt2, "subtotal_ht_eur"), Py.Item(receipt2, "tax_eur")), Py.Item(receipt2, "fees_eur")),
            Py.Item(receipt2, "total_ttc_eur"),
            "REC-002 total");
        AssertClose(
            Py.Multiply(Py.Item(receipt2, "total_ttc_eur"), Py.Item(Py.Item(receipt2, "conversion"), "fixture_rate_usd_per_eur")),
            Py.Item(Py.Item(receipt2, "conversion"), "total_usd_equivalent"),
            "REC-002 conversion");

        foreach (var receiptId in (string[])["REC-003", "REC-004"])
        {
            var receipt = LoadJson(Path.Combine(root, "receipts", $"{receiptId}.json"));
            var currencyKey = receiptId == "REC-003" ? "amount_eur" : "amount_usd";
            var totals = Py.Item(receipt, receiptId == "REC-003" ? "totals_eur" : "totals_usd");
            var reimbursable = Py.Sum(Py.Iter(Py.Item(receipt, "line_items"))
                .Where(item => Py.Truthy(Py.Item(item, "reimbursable")))
                .Select(item => Py.Item(item, currencyKey)));
            var notReimbursable = Py.Sum(Py.Iter(Py.Item(receipt, "line_items"))
                .Where(item => !Py.Truthy(Py.Item(item, "reimbursable")))
                .Select(item => Py.Item(item, currencyKey)));
            AssertClose(reimbursable, Py.Item(totals, "reimbursable"), $"{receiptId} reimbursable");
            AssertClose(notReimbursable, Py.Item(totals, "not_reimbursable"), $"{receiptId} not reimbursable");
            AssertClose(Py.Add(reimbursable, notReimbursable), Py.Item(totals, "grand_total"), $"{receiptId} total");
        }

        return receiptIds;
    }

    private static int ValidateItineraries(
        string root,
        Dictionary<PyKey, object?> flights,
        Dictionary<PyKey, object?> hotels,
        Dictionary<PyKey, object?> cars,
        HashSet<PyKey> employees,
        HashSet<PyKey> receipts,
        HashSet<PyKey> rules)
    {
        var count = 0;
        foreach (var path in Glob(Path.Combine(root, "itineraries"), "ITN-*.json"))
        {
            var itinerary = LoadJson(path);
            count++;
            if (!Py.Equal(Py.Get(itinerary, "generated"), "deterministic-synthetic"))
            {
                throw new PythonError($"{path}: missing deterministic synthetic marker");
            }

            if (!employees.Contains(new PyKey(Py.Item(itinerary, "traveler"))))
            {
                throw new PythonError($"{path}: unknown traveler {Py.Str(Py.Item(itinerary, "traveler"))}");
            }

            var receiptReferences = Py.Iter(Py.Item(itinerary, "receipts")).Select(id => new PyKey(id)).ToList();
            if (!receiptReferences.All(receipts.Contains))
            {
                throw new PythonError($"{path}: unknown receipt reference");
            }

            var ruleReferences = Py.Iter(Py.Item(itinerary, "policy_checks")).Select(check => new PyKey(Py.Item(check, "rule"))).ToList();
            if (!ruleReferences.All(rules.Contains))
            {
                throw new PythonError($"{path}: unknown policy reference");
            }

            var (start, end) = TripWindow(Py.Item(itinerary, "trip_window"));
            object? previousFlightDestination = null;
            foreach (var segment in Py.Iter(Py.Item(itinerary, "segments")))
            {
                var kind = Py.Item(segment, "kind");
                var kindKey = new PyKey(kind);
                if (kindKey.Equals(new PyKey("flight")) || kindKey.Equals(new PyKey("return_flight")))
                {
                    if (!flights.TryGetValue(new PyKey(Py.Item(segment, "id")), out var fixture))
                    {
                        throw new PythonError($"{path}: unknown flight {Py.Str(Py.Item(segment, "id"))}");
                    }

                    var origin = Py.Item(segment, "origin");
                    var destination = Py.Item(segment, "dest");
                    var fixtureOrigin = Py.Item(fixture, "origin");
                    var fixtureDestination = Py.Item(fixture, "dest");
                    if (!Py.Equal(origin, fixtureOrigin) || !Py.Equal(destination, fixtureDestination))
                    {
                        throw new PythonError($"{path}: route mismatch for {Py.Str(Py.Item(segment, "id"))}");
                    }

                    if (Py.Truthy(previousFlightDestination) && !Py.Equal(Py.Item(segment, "origin"), previousFlightDestination))
                    {
                        throw new PythonError($"{path}: disconnected flight before {Py.Str(Py.Item(segment, "id"))}");
                    }

                    previousFlightDestination = Py.Item(segment, "dest");
                }
                else if (Py.Equal(kind, "hotel"))
                {
                    if (!hotels.TryGetValue(new PyKey(Py.Item(segment, "id")), out var fixture)
                        || !Py.Equal(Py.Item(fixture, "city"), Py.Item(segment, "city")))
                    {
                        throw new PythonError($"{path}: invalid hotel reference {Py.Str(Py.Item(segment, "id"))}");
                    }

                    if (segment is PyDict fields && fields.ContainsKey("nights"))
                    {
                        long nights = Py.FromIsoFormat(Py.Item(segment, "check_out")).DayNumber
                            - Py.FromIsoFormat(Py.Item(segment, "check_in")).DayNumber;
                        if (!Py.Equal(nights, Py.Item(segment, "nights")))
                        {
                            throw new PythonError($"{path}: hotel night count mismatch");
                        }
                    }
                }
                else if (Py.Equal(kind, "car"))
                {
                    if (!cars.TryGetValue(new PyKey(Py.Item(segment, "id")), out var fixture)
                        || !Py.Equal(Py.Item(fixture, "city"), Py.Item(segment, "city")))
                    {
                        throw new PythonError($"{path}: invalid car reference {Py.Str(Py.Item(segment, "id"))}");
                    }
                }
                else
                {
                    throw new PythonError($"{path}: unsupported segment kind {Py.Str(kind)}");
                }

                foreach (var fieldName in (string[])["date", "check_in", "check_out", "pickup", "return"])
                {
                    // segment["kind"] above already proved that the segment is a dict.
                    if (segment is PyDict fields && fields.ContainsKey(fieldName))
                    {
                        var segmentDate = Py.FromIsoFormat(Py.Item(segment, fieldName));
                        if (segmentDate < start || segmentDate > end)
                        {
                            throw new PythonError($"{path}: {fieldName} outside trip window");
                        }
                    }
                }
            }

            var estimatedCost = Py.Get(itinerary, "estimated_cost_usd");
            if (Py.Truthy(estimatedCost))
            {
                if (estimatedCost is not PyDict costs)
                {
                    throw new PythonError($"'{Py.TypeName(estimatedCost)}' object has no attribute 'items'");
                }

                var expectedTotal = Py.Sum(costs.Where(pair => pair.Key != "total_reimbursable").Select(pair => pair.Value));
                AssertClose(expectedTotal, Py.Item(costs, "total_reimbursable"), $"{Path.GetFileName(path)} cost");
            }
        }

        return count;
    }

    // start, end = (date.fromisoformat(value) for value in trip_window)
    private static (DateOnly Start, DateOnly End) TripWindow(object? window)
    {
        var dates = new List<DateOnly>();
        foreach (var value in Py.Iter(window))
        {
            var date = Py.FromIsoFormat(value);
            if (dates.Count == 2)
            {
                throw new PythonError("too many values to unpack (expected 2)");
            }

            dates.Add(date);
        }

        return dates.Count == 2
            ? (dates[0], dates[1])
            : throw new PythonError($"not enough values to unpack (expected 2, got {dates.Count})");
    }
}

/// <summary>
/// A KeyError, TypeError, ValueError, or AttributeError from validate_fixtures.py; the message is what Python printed
/// after "Fixture validation failed: ".
/// </summary>
internal sealed class PythonError(string message) : Exception(message);

/// <summary>A value used as a dict key or set member: 1, 1.0, and True are the same key, and lists and dicts are unhashable.</summary>
internal readonly struct PyKey : IEquatable<PyKey>
{
    public PyKey(object? value) =>
        Value = value is PyList or PyDict ? throw new PythonError($"unhashable type: '{Py.TypeName(value)}'") : value;

    public object? Value { get; }

    public bool Equals(PyKey other) => Py.Equal(Value, other.Value);

    public override bool Equals(object? obj) => obj is PyKey other && Equals(other);

    public override int GetHashCode() => Value switch
    {
        null => 0,
        string text => StringComparer.Ordinal.GetHashCode(text),
        _ => Py.Number(Value)?.GetHashCode() ?? Value.GetHashCode(),
    };
}

/// <summary>
/// The Python behavior validate_fixtures.py relies on, for the values json.loads returns: dict (an ordered dictionary
/// where a repeated key keeps its first position and its last value), list, str, int (long), float (double), bool,
/// and None (null). Failures raise <see cref="PythonError"/> with Python's message.
/// </summary>
internal static class Py
{
    /// <summary>json.loads: a number with a fraction or an exponent is a float, any other number an int.</summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    public static object? Loads(string text)
    {
        if (text.StartsWith('\uFEFF'))
        {
            throw new JsonException("Unexpected UTF-8 BOM (decode using utf-8-sig): line 1 column 1 (char 0)");
        }

        using var document = JsonDocument.Parse(text);
        return FromJson(document.RootElement);
    }

    public static string TypeName(object? value) => value switch
    {
        null => "NoneType",
        bool => "bool",
        long => "int",
        double => "float",
        string => "str",
        PyList => "list",
        PyDict => "dict",
        _ => value.GetType().Name,
    };

    /// <summary>value[key]</summary>
    public static object? Item(object? value, string key) => value switch
    {
        PyDict dict => dict.TryGetValue(key, out var item) ? item : throw new PythonError(Repr(key)),
        PyList => throw new PythonError("list indices must be integers or slices, not str"),
        string => throw new PythonError("string indices must be integers, not 'str'"),
        _ => throw new PythonError($"'{TypeName(value)}' object is not subscriptable"),
    };

    /// <summary>value.get(key, fallback)</summary>
    public static object? Get(object? value, string key, object? fallback = null) => value is PyDict dict
        ? dict.TryGetValue(key, out var item) ? item : fallback
        : throw new PythonError($"'{TypeName(value)}' object has no attribute 'get'");

    /// <summary>for item in value: a list's items, a dict's keys, or a string's characters.</summary>
    public static IEnumerable<object?> Iter(object? value) => value switch
    {
        PyList list => list,
        PyDict dict => dict.Keys,
        string text => text.EnumerateRunes().Select(rune => (object?)rune.ToString()),
        _ => throw new PythonError($"'{TypeName(value)}' object is not iterable"),
    };

    /// <summary>bool(value)</summary>
    public static bool Truthy(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        long whole => whole != 0,
        double number => number != 0,
        string text => text.Length > 0,
        PyList list => list.Count > 0,
        PyDict dict => dict.Count > 0,
        _ => true,
    };

    /// <summary>left == right</summary>
    public static bool Equal(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (Number(left) is { } a && Number(right) is { } b)
        {
            return a == b;
        }

        return (left, right) switch
        {
            (string s, string t) => s == t,
            (PyList l, PyList m) => l.Count == m.Count && l.Zip(m).All(pair => Equal(pair.First, pair.Second)),
            (PyDict d, PyDict e) => d.Count == e.Count && d.All(pair => e.TryGetValue(pair.Key, out var other) && Equal(pair.Value, other)),
            _ => false,
        };
    }

    /// <summary>The value of an int, float, or bool; null for other types.</summary>
    public static double? Number(object? value) => value switch
    {
        long whole => whole,
        double number => number,
        bool flag => flag ? 1 : 0,
        _ => null,
    };

    /// <summary>left + right</summary>
    public static object Add(object? left, object? right)
    {
        if (left is long or bool && right is long or bool)
        {
            return Whole(left) + Whole(right);
        }

        if (Number(left) is { } a && Number(right) is { } b)
        {
            return a + b;
        }

        return (left, right) switch
        {
            (string s, string t) => s + t,
            (PyList l, PyList m) => l.Concat(m).ToList(),
            (string, _) => throw new PythonError($"can only concatenate str (not \"{TypeName(right)}\") to str"),
            (PyList, _) => throw new PythonError($"can only concatenate list (not \"{TypeName(right)}\") to list"),
            _ => throw new PythonError($"unsupported operand type(s) for +: '{TypeName(left)}' and '{TypeName(right)}'"),
        };
    }

    /// <summary>left * right</summary>
    public static object Multiply(object? left, object? right)
    {
        if (left is long or bool && right is long or bool)
        {
            return Whole(left) * Whole(right);
        }

        if (Number(left) is { } a && Number(right) is { } b)
        {
            return a * b;
        }

        // Python repeats a str or list by an int. The only caller hands the product to round(), which rejects every
        // str and list, so the sequence stands in for its repetition.
        return (left, right) switch
        {
            (string or PyList, long or bool) => left,
            (long or bool, string or PyList) => right,
            (string or PyList, double) or (double, string or PyList) => throw new PythonError("can't multiply sequence by non-int of type 'float'"),
            _ => throw new PythonError($"unsupported operand type(s) for *: '{TypeName(left)}' and '{TypeName(right)}'"),
        };
    }

    /// <summary>
    /// sum(values) as Python 3.12 adds: ints exactly while every value is an int, then floats with Neumaier
    /// compensation (ints added to a float total are not compensated).
    /// </summary>
    public static object Sum(IEnumerable<object?> values)
    {
        object total = 0L;
        double sum = 0, compensation = 0;
        var floats = false;
        foreach (var value in values)
        {
            if (!floats)
            {
                total = value is long or bool ? Whole(total) + Whole(value) : Add(total, value);
                if (total is double start)
                {
                    floats = true;
                    sum = start;
                }

                continue;
            }

            switch (value)
            {
                case double x:
                    var t = sum + x;
                    compensation += Math.Abs(sum) >= Math.Abs(x) ? (sum - t) + x : (x - t) + sum;
                    sum = t;
                    break;
                case long or bool:
                    sum += Whole(value);
                    break;
                default:
                    return Add(Compensated(sum, compensation), value);
            }
        }

        return floats ? Compensated(sum, compensation) : total;
    }

    /// <summary>
    /// round(value, 2), as hundredths for <see cref="SameRound"/>: a BigInteger for a finite number (Python rounds the
    /// exact binary value half to even), or the double itself for infinity and NaN.
    /// </summary>
    public static object Round2(object? value) => value switch
    {
        long or bool => (BigInteger)Whole(value) * 100,
        double number when double.IsFinite(number) => Hundredths(number),
        double number => number,
        _ => throw new PythonError($"type {TypeName(value)} doesn't define __round__ method"),
    };

    /// <summary>round(a, 2) == round(b, 2) for results of <see cref="Round2"/>.</summary>
    public static bool SameRound(object left, object right) => (left, right) switch
    {
        (BigInteger a, BigInteger b) => a == b,
        (double a, double b) => a == b,
        _ => false,
    };

    /// <summary>f"{value:.2f}" for a number: the exact binary value rounded half to even, as Python formats it.</summary>
    public static string Format2(object? value)
    {
        switch (value)
        {
            case long or bool:
                return Whole(value).ToString(CultureInfo.InvariantCulture) + ".00";
            case double number when double.IsNaN(number):
                return "nan";
            case double number when double.IsInfinity(number):
                return number > 0 ? "inf" : "-inf";
            case double number:
                var hundredths = BigInteger.Abs(Hundredths(number));
                var sign = double.IsNegative(number) ? "-" : "";
                return string.Create(CultureInfo.InvariantCulture, $"{sign}{hundredths / 100}.{(int)(hundredths % 100):00}");
            default:
                throw new PythonError($"Unknown format code 'f' for object of type '{TypeName(value)}'");
        }
    }

    /// <summary>value &gt; limit</summary>
    public static bool Greater(object? value, long limit) => Number(value) is { } number
        ? number > limit
        : throw new PythonError($"'>' not supported between instances of '{TypeName(value)}' and 'int'");

    /// <summary>
    /// date.fromisoformat(value) as Python 3.12 parses it: YYYY-MM-DD, YYYYMMDD, or an ISO week date such as
    /// 2027-W41-1, with Python's messages for strings it rejects.
    /// </summary>
    public static DateOnly FromIsoFormat(object? value)
    {
        if (value is not string text)
        {
            throw new PythonError("fromisoformat: argument must be str");
        }

        // Python measures the UTF-8 length, so text with non-ASCII characters never parses.
        var parsed = Encoding.UTF8.GetByteCount(text) is 7 or 8 or 10 ? ParseIsoDate(text) : null;
        if (parsed is not var (year, month, day))
        {
            throw new PythonError($"Invalid isoformat string: {Repr(text)}");
        }

        if (year is < 1 or > 9999)
        {
            throw new PythonError(string.Create(CultureInfo.InvariantCulture, $"year {year} is out of range"));
        }

        if (month is < 1 or > 12)
        {
            throw new PythonError("month must be in 1..12");
        }

        if (day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            throw new PythonError("day is out of range for month");
        }

        return new DateOnly(year, month, day);
    }

    /// <summary>str(value), as an f-string shows it.</summary>
    public static string Str(object? value) => value switch
    {
        null => "None",
        bool flag => flag ? "True" : "False",
        long whole => whole.ToString(CultureInfo.InvariantCulture),
        double number => FloatRepr(number),
        string text => text,
        PyList list => "[" + string.Join(", ", list.Select(Repr)) + "]",
        PyDict dict => "{" + string.Join(", ", dict.Select(pair => $"{Repr(pair.Key)}: {Repr(pair.Value)}")) + "}",
        _ => value.ToString() ?? "",
    };

    /// <summary>repr(value)</summary>
    public static string Repr(object? value)
    {
        if (value is not string text)
        {
            return Str(value);
        }

        var quote = text.Contains('\'') && !text.Contains('"') ? '"' : '\'';
        var result = new StringBuilder().Append(quote);
        foreach (var rune in text.EnumerateRunes())
        {
            var escaped = rune.Value switch
            {
                '\\' => @"\\",
                '\t' => @"\t",
                '\n' => @"\n",
                '\r' => @"\r",
                _ when rune.Value == quote => "\\" + quote,
                _ when IsPrintable(rune) => rune.ToString(),
                < 0x100 => string.Create(CultureInfo.InvariantCulture, $"\\x{rune.Value:x2}"),
                < 0x10000 => string.Create(CultureInfo.InvariantCulture, $"\\u{rune.Value:x4}"),
                _ => string.Create(CultureInfo.InvariantCulture, $"\\U{rune.Value:x8}"),
            };
            result.Append(escaped);
        }

        return result.Append(quote).ToString();
    }

    private static object? FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => ToDict(element),
        JsonValueKind.Array => element.EnumerateArray().Select(FromJson).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.GetRawText().AsSpan().IndexOfAny(".eE") < 0 && element.TryGetInt64(out var whole) => whole,
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static PyDict ToDict(JsonElement element)
    {
        var dict = new PyDict(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            dict[property.Name] = FromJson(property.Value);
        }

        return dict;
    }

    private static long Whole(object? value) => value switch
    {
        long whole => whole,
        bool flag => flag ? 1 : 0,
        _ => throw new InvalidCastException($"Expected an int, not {TypeName(value)}."),
    };

    // CPython adds the compensation once at the end, unless it is zero or not finite.
    private static double Compensated(double sum, double compensation) =>
        compensation != 0 && double.IsFinite(compensation) ? sum + compensation : sum;

    // number * 100, rounded half to even from the exact binary value.
    private static BigInteger Hundredths(double number)
    {
        var bits = BitConverter.DoubleToInt64Bits(number);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xF_FFFF_FFFF_FFFFL;
        if (exponent == 0)
        {
            exponent = 1;
        }
        else
        {
            mantissa |= 1L << 52;
        }

        exponent -= 1075;
        var scaled = (BigInteger)mantissa * 100;
        BigInteger result;
        if (exponent >= 0)
        {
            result = scaled << exponent;
        }
        else
        {
            var denominator = BigInteger.One << -exponent;
            result = BigInteger.DivRem(scaled, denominator, out var remainder);
            var twice = remainder * 2;
            if (twice > denominator || (twice == denominator && !result.IsEven))
            {
                result += 1;
            }
        }

        return bits < 0 ? -result : result;
    }

    // repr(float): the shortest digits that round-trip, in exponent form below 1e-4 and from 1e16 up.
    private static string FloatRepr(double number)
    {
        if (double.IsNaN(number))
        {
            return "nan";
        }

        if (double.IsInfinity(number))
        {
            return number > 0 ? "inf" : "-inf";
        }

        var text = number.ToString("R", CultureInfo.InvariantCulture);
        var sign = text.StartsWith('-') ? "-" : "";
        text = text.TrimStart('-');
        var exponentAt = text.IndexOf('E', StringComparison.Ordinal);
        var mantissa = exponentAt < 0 ? text : text[..exponentAt];
        var exponent = exponentAt < 0 ? 0 : int.Parse(text[(exponentAt + 1)..], CultureInfo.InvariantCulture);
        var point = mantissa.IndexOf('.', StringComparison.Ordinal);
        var digits = mantissa.Replace(".", "", StringComparison.Ordinal);
        var decimalPoint = (point < 0 ? mantissa.Length : point) + exponent;
        var significant = digits.TrimStart('0');
        decimalPoint -= digits.Length - significant.Length;
        digits = significant.TrimEnd('0');
        if (digits.Length == 0)
        {
            return sign + "0.0";
        }

        if (decimalPoint is < -3 or > 16)
        {
            var power = decimalPoint - 1;
            var fraction = digits.Length > 1 ? "." + digits[1..] : "";
            return string.Create(CultureInfo.InvariantCulture, $"{sign}{digits[0]}{fraction}e{(power < 0 ? '-' : '+')}{Math.Abs(power):00}");
        }

        return sign + (decimalPoint <= 0
            ? "0." + new string('0', -decimalPoint) + digits
            : decimalPoint >= digits.Length
                ? digits + new string('0', decimalPoint - digits.Length) + ".0"
                : digits[..decimalPoint] + "." + digits[decimalPoint..]);
    }

    // str.isprintable() for one character: anything but controls, format characters, surrogates, private use,
    // unassigned code points, and separators other than the space.
    private static bool IsPrintable(Rune rune) => rune.Value == ' ' || Rune.GetUnicodeCategory(rune) is not (
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse
        or UnicodeCategory.OtherNotAssigned or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.SpaceSeparator);

    // CPython's parse_isoformat_date: digits are ASCII only, and the week form goes through iso_to_ymd.
    private static (int Year, int Month, int Day)? ParseIsoDate(string text)
    {
        var position = 0;
        char At(int index) => index < text.Length ? text[index] : '\0';
        bool Digits(int count, out int value)
        {
            value = 0;
            for (var i = 0; i < count; i++, position++)
            {
                if (!char.IsAsciiDigit(At(position)))
                {
                    return false;
                }

                value = (value * 10) + (At(position) - '0');
            }

            return true;
        }

        if (!Digits(4, out var year))
        {
            return null;
        }

        var separated = At(position) == '-';
        if (separated)
        {
            position++;
        }

        if (At(position) == 'W')
        {
            position++;
            if (!Digits(2, out var week))
            {
                return null;
            }

            var weekday = 1;
            if (position < text.Length && ((separated && At(position++) != '-') || !Digits(1, out weekday)))
            {
                return null;
            }

            if (year is < 1 or > 9999 || week < 1 || week > ISOWeek.GetWeeksInYear(year) || weekday is < 1 or > 7)
            {
                return null;
            }

            var date = DateOnly.FromDateTime(ISOWeek.ToDateTime(year, week, (DayOfWeek)(weekday % 7)));
            return (date.Year, date.Month, date.Day);
        }

        if (!Digits(2, out var month) || (separated && At(position++) != '-') || !Digits(2, out var day))
        {
            return null;
        }

        return (year, month, day);
    }
}
