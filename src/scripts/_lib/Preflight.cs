// Model readiness rules for the file-based apps in src/scripts: `#:include _lib/Preflight.cs`. Used by preflight.cs
// (catalog, quota, and image builds) and check-deployment.cs (the five deployment names).
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>One model the session needs in the chosen region, with the quota that must be left for it.</summary>
/// <param name="Name">The deployment name, or the name of an advanced check.</param>
/// <param name="CatalogName">The model name in the regional model catalog.</param>
/// <param name="Version">The model version.</param>
/// <param name="Sku">The deployment SKU.</param>
/// <param name="QuotaName">The usage record (<c>name.value</c>) whose remaining quota is checked.</param>
/// <param name="MinimumRemaining">The quota that must be left: the deployment's capacity.</param>
/// <param name="Capability">A catalog capability that must be <c>"true"</c>, or null.</param>
public sealed record ModelRequirement(
    string Name,
    string CatalogName,
    string Version,
    string Sku,
    string QuotaName,
    int MinimumRemaining,
    string? Capability = null);

/// <summary>Who and where a preflight report was taken for.</summary>
public sealed record PreflightTarget(string SubscriptionId, string SubscriptionName, string? PrincipalId, string Location, DateTimeOffset CheckedAt);

/// <summary>
/// The region checks of <c>scripts/preflight.sh</c>: the five model deployments setup creates and the optional
/// fine-tuning capability, judged against the regional model catalog and quota usage.
/// </summary>
public static class Preflight
{
    /// <summary>
    /// The five deployments setup creates. Keep them in step with the model deployments of the infrastructure; the
    /// minimum remaining quota is each deployment's capacity.
    /// </summary>
    public static IReadOnlyList<ModelRequirement> CoreModels { get; } =
    [
        new("gpt-5.4", "gpt-5.4", "2026-03-05", "GlobalStandard", "OpenAI.GlobalStandard.gpt-5.4", 300),
        new("gpt-5.4-mini", "gpt-5.4-mini", "2026-03-17", "GlobalStandard", "OpenAI.GlobalStandard.gpt-5.4-mini", 300),
        new("gpt-4.1-mini", "gpt-4.1-mini", "2025-04-14", "GlobalStandard", "OpenAI.GlobalStandard.gpt4.1-mini", 100),
        new("model-router", "model-router", "2025-11-18", "GlobalStandard", "OpenAI.GlobalStandard.ModelRouter", 300),
        new("insights-judge", "gpt-5.6-sol", "2026-07-09", "GlobalStandard", "OpenAI.GlobalStandard.gpt-5.6-sol", 500),
    ];

    /// <summary>Optional capabilities: findings become warnings, never NOT READY.</summary>
    public static IReadOnlyList<ModelRequirement> AdvancedModels { get; } =
    [
        new("gpt-4.1-mini-fine-tuning", "gpt-4.1-mini", "2025-04-14", "GlobalStandard", "OpenAI.GlobalStandard.gpt4.1-mini-finetune", 10, "globalFineTune"),
    ];

    private static readonly string[] Notes =
    [
        "gpt-oss models are intentionally excluded from fine-tuning.",
        "Agent Optimizer is generally available; no preview or allow-list access is needed.",
        "Foundry and Microsoft Learn MCP status is verified in VS Code Agent mode.",
    ];

    // Offers (quotaId prefixes) that run on free or promotional credits, whatever their spending limit.
    private static readonly string[] CreditOffers = ["FreeTrial_", "AzureForStudents_", "AzurePass_", "Sponsored_"];

    /// <summary>
    /// Whether a subscription runs on credits, from the <c>subscriptionPolicies</c> of its Azure Resource Manager
    /// resource: its spending limit is on, or its offer (<c>quotaId</c>) is a free or promotional one.
    /// </summary>
    public static bool RunsOnCredits(JsonObject? policies) =>
        string.Equals(Text(policies?["spendingLimit"]), "On", StringComparison.OrdinalIgnoreCase)
        || (Text(policies?["quotaId"]) is { } offer && CreditOffers.Any(prefix => offer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether a service in <c>azure.yaml</c> builds its image remotely with ACR Tasks (<c>docker.remoteBuild: true</c>).</summary>
    public static bool BuildsRemotely(JsonObject manifest) =>
        (manifest["services"] as JsonObject ?? []).Any(service =>
            service.Value is JsonObject definition && definition["docker"] is JsonObject docker && IsTrue(docker["remoteBuild"]));

    /// <summary>
    /// What stops the image builds, or null. ACR doesn't run tasks that free credits pay for, so a subscription that runs
    /// on credits has to build the images locally with Docker.
    /// </summary>
    public static string? ImageBuildProblem(JsonObject? policies, bool buildsRemotely) =>
        buildsRemotely && RunsOnCredits(policies)
            ? $"Image builds: this subscription runs on credits (offer {Text(policies?["quotaId"]) ?? "unknown"}, spending limit "
                + $"{Text(policies?["spendingLimit"]) ?? "unknown"}), and ACR Tasks don't run on free credits. Set remoteBuild: false for both "
                + "services in azure.yaml so azd builds the images locally with Docker, then start Docker and try again. See \"Container images "
                + "and ACR Tasks\" in scripts/README.md."
            : null;

    /// <summary>
    /// The readiness report of <c>preflight.sh</c>, key for key, from the <c>value</c> items of the regional
    /// <c>models</c> and <c>usages</c> APIs.
    /// </summary>
    /// <remarks>
    /// One deliberate difference: a model counts as <c>available</c> only when the catalog also offers its SKU
    /// (<c>catalog_available</c>) and its quota is ready. The shell version ignored the SKU there, although a deployment
    /// without it fails.
    /// </remarks>
    public static JsonObject Report(PreflightTarget target, IEnumerable<JsonObject> catalog, IEnumerable<JsonObject> usages)
    {
        ArgumentNullException.ThrowIfNull(target);
        var models = IndexCatalog(catalog);
        var quotas = IndexQuotas(usages);
        var core = Evaluate(CoreModels, models, quotas);
        var advanced = Evaluate(AdvancedModels, models, quotas);
        var missing = core.Where(pair => !IsTrue(pair.Value?["available"])).Select(pair => (JsonNode?)pair.Key).ToArray();
        var warnings = new JsonArray();
        foreach (var (name, status) in core.Concat(advanced))
        {
            if (status?["catalog"] is JsonObject record && Text(record["lifecycle_status"]) is { Length: > 0 } lifecycle && lifecycle != "GenerallyAvailable")
            {
                warnings.Add((JsonNode)$"{name} {Text(record["version"])} lifecycle is {lifecycle}");
            }

            if (!IsTrue(status?["quota_ready"]))
            {
                warnings.Add((JsonNode)$"{name} has insufficient remaining quota");
            }
        }

        return new JsonObject
        {
            ["checked_at"] = target.CheckedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'+00:00'", CultureInfo.InvariantCulture),
            ["subscription_id"] = target.SubscriptionId,
            ["subscription_name"] = target.SubscriptionName,
            ["principal_id"] = target.PrincipalId,
            ["location"] = target.Location,
            ["core_models"] = core,
            ["advanced_models"] = advanced,
            ["core_ready"] = missing.Length == 0,
            ["missing_core_models"] = new JsonArray(missing),
            ["warnings"] = warnings,
            ["notes"] = new JsonArray([.. Notes.Select(note => (JsonNode?)note)]),
        };
    }

    /// <summary>The report for console output and recordings: subscription and principal replaced by <c>&lt;redacted&gt;</c>.</summary>
    public static JsonObject Redact(JsonObject report)
    {
        var copy = report.DeepClone().AsObject();
        foreach (var key in new[] { "subscription_id", "subscription_name", "principal_id" })
        {
            copy[key] = "<redacted>";
        }

        return copy;
    }

    /// <summary>One actionable line per unavailable model in <paramref name="section"/> (<c>core_models</c> or <c>advanced_models</c>).</summary>
    public static IReadOnlyList<string> Problems(JsonObject report, string section = "core_models")
    {
        var location = Text(report["location"]);
        var problems = new List<string>();
        foreach (var (name, node) in report[section] as JsonObject ?? [])
        {
            if (node is not JsonObject status || IsTrue(status["available"]))
            {
                continue;
            }

            var model = $"{Text(status["catalog_name"])} {Text(status["required_version"])}";
            if (status["catalog"] is not JsonObject record)
            {
                problems.Add($"{name}: {model} is not in the {location} model catalog.");
            }
            else if (!(record["skus"] as JsonArray ?? []).Any(sku => Text(sku) == Text(status["required_sku"])))
            {
                problems.Add($"{name}: {model} has no {Text(status["required_sku"])} SKU in {location}.");
            }
            else if (!IsTrue(status["catalog_available"]))
            {
                problems.Add($"{name}: {model} does not support {Text(status["required_capability"])} in {location}.");
            }

            var minimum = status["minimum_remaining_quota"]?.GetValue<int>() ?? 0;
            if (status["quota"] is not JsonObject quota)
            {
                problems.Add($"{name}: quota {Text(status["quota_name"])} is not reported for {location}; it needs {minimum} available.");
            }
            else if (!IsTrue(status["quota_ready"]))
            {
                problems.Add($"{name}: quota {Text(status["quota_name"])} has {Number(quota["remaining"]).ToString("0.##", CultureInfo.InvariantCulture)} left in {location}; it needs {minimum}.");
            }
        }

        return problems;
    }

    // available[name][version] = record; the first catalog item for a name and version wins, as with dict.setdefault.
    private static Dictionary<string, Dictionary<string, JsonObject>> IndexCatalog(IEnumerable<JsonObject> catalog)
    {
        var available = new Dictionary<string, Dictionary<string, JsonObject>>(StringComparer.Ordinal);
        foreach (var item in catalog)
        {
            var model = item["model"] as JsonObject ?? [];
            if (Text(model["name"]) is not { Length: > 0 } name || Text(model["version"]) is not { Length: > 0 } version)
            {
                continue;
            }

            var skus = (model["skus"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var record = new JsonObject
            {
                ["version"] = version,
                ["lifecycle_status"] = Text(model["lifecycleStatus"]) ?? "Unknown",
                ["deprecation"] = SortKeys(model["deprecation"]) ?? new JsonObject(),
                ["skus"] = Sorted(skus.Select(sku => Text(sku["name"])).OfType<string>().Where(skuName => skuName.Length > 0)),
                ["sku_deprecation_dates"] = Sorted(skus
                    .Where(sku => Text(sku["name"]) is { Length: > 0 } && Text(sku["deprecationDate"]) is { Length: > 0 })
                    .Select(sku => $"{Text(sku["name"])}:{Text(sku["deprecationDate"])}")),
                ["capabilities"] = SortKeys(model["capabilities"]) ?? new JsonObject(),
            };
            var versions = available.TryGetValue(name, out var existing) ? existing : available[name] = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            versions.TryAdd(version, record);
        }

        return available;
    }

    // quota_by_name[name.value]; a later usage record with the same name wins, as in a dict comprehension.
    private static Dictionary<string, JsonObject> IndexQuotas(IEnumerable<JsonObject> usages)
    {
        var quotas = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var item in usages)
        {
            var name = item["name"] as JsonObject ?? [];
            if (Text(name["value"]) is not { Length: > 0 } quotaName)
            {
                continue;
            }

            var current = Number(item["currentValue"]);
            var limit = Number(item["limit"]);
            quotas[quotaName] = new JsonObject
            {
                ["localized_name"] = Text(name["localizedValue"]),
                ["current"] = current,
                ["limit"] = limit,
                ["remaining"] = limit - current,
                ["unit"] = item["unit"]?.DeepClone(),
            };
        }

        return quotas;
    }

    private static JsonObject Evaluate(
        IReadOnlyList<ModelRequirement> requirements,
        Dictionary<string, Dictionary<string, JsonObject>> models,
        Dictionary<string, JsonObject> quotas)
    {
        var result = new JsonObject();
        foreach (var requirement in requirements)
        {
            var record = models.TryGetValue(requirement.CatalogName, out var versions) && versions.TryGetValue(requirement.Version, out var found) ? found : null;
            var capabilityReady = requirement.Capability is null
                || (record?["capabilities"] is JsonObject capabilities && Text(capabilities[requirement.Capability]) == "true");
            var quota = quotas.GetValueOrDefault(requirement.QuotaName);
            var quotaReady = quota is not null && Number(quota["remaining"]) >= requirement.MinimumRemaining;
            var catalogAvailable = record is not null
                && (record["skus"] as JsonArray ?? []).Any(sku => Text(sku) == requirement.Sku)
                && capabilityReady;
            result[requirement.Name] = new JsonObject
            {
                ["catalog_name"] = requirement.CatalogName,
                ["required_version"] = requirement.Version,
                ["required_sku"] = requirement.Sku,
                ["required_capability"] = requirement.Capability,
                ["catalog_available"] = catalogAvailable,
                ["quota_name"] = requirement.QuotaName,
                ["minimum_remaining_quota"] = requirement.MinimumRemaining,
                ["quota_ready"] = quotaReady,
                ["available"] = catalogAvailable && quotaReady,
                ["catalog"] = record?.DeepClone(),
                ["quota"] = quota?.DeepClone(),
            };
        }

        return result;
    }

    // The shell version read the catalog through `az rest -o json`, which sorts object keys; keep that order.
    private static JsonNode? SortKeys(JsonNode? node) => node switch
    {
        JsonObject mapping => new JsonObject(mapping.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, SortKeys(pair.Value)))),
        JsonArray list => new JsonArray([.. list.Select(SortKeys)]),
        _ => node?.DeepClone(),
    };

    // Python's sorted(set(...)) of strings: unique values ordered by code point.
    private static JsonArray Sorted(IEnumerable<string> values) =>
        new([.. values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(value => (JsonNode?)value)]);

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static double Number(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.Number ? value.GetValue<double>() : 0;

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.GetValueKind() == JsonValueKind.True;
}
