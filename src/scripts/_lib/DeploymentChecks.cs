// Deployment checks for the file-based apps in src/scripts: `#:include _lib/DeploymentChecks.cs` next to
// _common/ConsoleOutput.cs and _lib/Preflight.cs (the five deployment names).
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ContosoTravel.Scripts;

/// <summary>A role the session expects a principal to hold on a resource.</summary>
/// <param name="Role">The role name (role definitions are matched by name, as Bicep's <c>roleDefinitions()</c> assigns them).</param>
/// <param name="Scope">The resource ID the role must apply to.</param>
public sealed record RoleExpectation(string Role, string Scope);

/// <summary>One role assignment of a principal, with its role definition resolved to a name.</summary>
public sealed record RoleGrant(string Role, string Scope);

/// <summary>One check of <c>check-deployment.cs</c>.</summary>
/// <param name="Name">The name in the result and in <c>--skip</c>.</param>
/// <param name="Title">The title in messages for people.</param>
/// <param name="ExitCode">The exit code when this is the first check that fails; 0 for an informational check.</param>
/// <param name="Settles">
/// True when the check can fail for a few minutes right after a deploy and then pass without any change: the new agent
/// version activating, the new web revision starting, and the portal's health while both settle.
/// </param>
/// <param name="Informational">
/// True when the check only shows what it finds and never fails, like the trace counts the original 03-check displayed:
/// its problems are warnings (<see cref="DeploymentChecks.Outcome"/>).
/// </param>
public sealed record CheckDefinition(string Name, string Title, int ExitCode, bool Settles = false, bool Informational = false);

/// <summary>
/// The pure parts of <c>check-deployment.cs</c> (the port of <c>scripts/03-check.sh</c>): the checks and their exit
/// codes, naming guards, model deployments, the portal's <c>/api/health</c> schema, the web revision, registry
/// settings, and role coverage.
/// </summary>
public static partial class DeploymentChecks
{
    /// <summary>Invoking the agent endpoint: the web app's identity on the Foundry project (D9).</summary>
    public const string AgentConsumerRole = "Foundry Agent Consumer";

    /// <summary>Foundry account access (endpoint selector and version metadata).</summary>
    public const string FoundryUserRole = "Foundry User";

    /// <summary>Presenter access that Hosted Agent Insights requires.</summary>
    public const string ProjectManagerRole = "Foundry Project Manager";

    /// <summary>Entra ID telemetry ingestion into Application Insights.</summary>
    public const string MetricsPublisherRole = "Monitoring Metrics Publisher";

    /// <summary>Reading Application Insights (Insights runs, trace queries).</summary>
    public const string MonitoringReaderRole = "Monitoring Reader";

    /// <summary>The pull role for registries in <c>LegacyRegistryPermissions</c> mode.</summary>
    public const string AcrPullRole = "AcrPull";

    /// <summary>The pull role for registries in <c>AbacRepositoryPermissions</c> mode, which ignore AcrPull.</summary>
    public const string RepositoryReaderRole = "Container Registry Repository Reader";

    /// <summary>The portal's <c>/api/health</c> fields besides <c>status</c> (the Python portal's schema, kept by the .NET portal).</summary>
    public static IReadOnlyList<string> HealthFields { get; } =
        ["agent", "state", "active_version", "latest_version", "version_status", "model", "configuration", "instruction_sha"];

    /// <summary>The naming guard. It runs before every other check and cannot be skipped.</summary>
    public static CheckDefinition EnvironmentCheck { get; } = new("environment", "Environment", 2);

    /// <summary>The checks after the naming guard, in report order.</summary>
    public static IReadOnlyList<CheckDefinition> Checks { get; } =
    [
        new("model-deployments", "Model deployments", 9),
        new("agent", "Hosted agent", 10, Settles: true),
        new("web-health", "Web health", 3, Settles: true),
        new("web-revision", "Web revision", 12, Settles: true),
        new("web-identity", "Web identity", 4),
        new("registry", "Container registry", 11),
        new("project-foundry-user", "Foundry project identity", 5),
        new("project-monitoring-reader", "Foundry project identity", 6),
        new("presenter-project-manager", "Presenter", 7),
        new("presenter-monitoring-reader", "Presenter", 8),
        new("traces", "Traces", 0, Informational: true),
    ];

    /// <summary>The check named <paramref name="name"/> in <see cref="Checks"/>.</summary>
    public static CheckDefinition Check(string name) =>
        Checks.FirstOrDefault(check => check.Name == name) ?? throw new ArgumentException($"There is no check named {name}.", nameof(name));

    /// <summary>
    /// The names <c>--skip</c> lists, comma-separated or repeated. The postup hook skips <c>traces</c>: a deployment
    /// that has just finished has served no requests yet, and the presenter's new Monitoring Reader role may still be
    /// propagating.
    /// </summary>
    /// <exception cref="ScriptException">A name is not one of <see cref="Checks"/> (exit code 2), including the naming guard.</exception>
    public static IReadOnlySet<string> SkippedChecks(IEnumerable<string>? values)
    {
        var names = (values ?? [])
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);
        var unknown = names.Where(name => !Checks.Any(check => check.Name == name)).ToList();
        return unknown.Count == 0
            ? names
            : throw new ScriptException(
                $"Cannot skip {string.Join(", ", unknown)}. Skip any of {string.Join(", ", Checks.Select(check => check.Name))}.",
                exitCode: 2);
    }

    /// <summary>True when checks failed and every one of them can still pass by waiting (<see cref="CheckDefinition.Settles"/>).</summary>
    public static bool CanSettle(IReadOnlyCollection<CheckDefinition> failed) => failed.Count > 0 && failed.All(check => check.Settles);

    /// <summary>
    /// The problems that fail <paramref name="check"/> and the warnings it shows instead. An informational check never
    /// fails: each problem, followed by the fix, becomes a warning.
    /// </summary>
    public static (IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings) Outcome(
        CheckDefinition check, IReadOnlyList<string> problems, string? fix) =>
        check.Informational
            ? ([], [.. problems.Select(problem => fix is null ? problem : $"{problem.TrimEnd('.')}. {fix.TrimEnd('.')}")])
            : (problems, []);

    /// <summary>True for an environment name setup generates: <c>contoso-travel-NNNNNN</c>.</summary>
    public static bool IsSessionEnvironment(string name) => EnvironmentPattern().IsMatch(name);

    /// <summary>True for a resource group setup generates: <c>rg-contoso-travel-NNNNNN</c>. Every other group is refused.</summary>
    public static bool IsSessionResourceGroup(string name) => ResourceGroupPattern().IsMatch(name);

    /// <summary>The Foundry account ID of a project ID (<c>.../accounts/{account}/projects/{project}</c>).</summary>
    public static string AccountScope(string projectId)
    {
        var index = projectId.IndexOf("/projects/", StringComparison.OrdinalIgnoreCase);
        return index < 0 ? projectId : projectId[..index];
    }

    /// <summary>The last segment of a resource ID: the resource name.</summary>
    public static string ResourceName(string resourceId) => resourceId.TrimEnd('/').Split('/')[^1];

    /// <summary>One line per required model deployment that is missing or not <c>Succeeded</c>.</summary>
    /// <param name="deployments">The <c>value</c> items of <c>GET {account}/deployments</c>.</param>
    public static IReadOnlyList<string> ModelDeploymentProblems(IEnumerable<JsonObject> deployments)
    {
        var states = deployments
            .Where(deployment => Text(deployment["name"]) is not null)
            .GroupBy(deployment => Text(deployment["name"])!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Text(group.First()["properties"]?["provisioningState"]) ?? "Unknown", StringComparer.Ordinal);
        return
        [
            .. Preflight.CoreModels
                .Select(model => (model.Name, State: states.GetValueOrDefault(model.Name, "missing")))
                .Where(model => model.State != "Succeeded")
                .Select(model => $"{model.Name} is {model.State}"),
        ];
    }

    /// <summary>Problems with a 200 response of the portal's <c>/api/health</c>; empty when it matches the schema and the version is active.</summary>
    public static IReadOnlyList<string> HealthProblems(JsonNode? body)
    {
        if (body is not JsonObject health)
        {
            return ["the response is not a JSON object"];
        }

        var problems = new List<string>();
        if (Text(health["status"]) != "ok")
        {
            problems.Add($"status is {Describe(health["status"])}, expected \"ok\"");
        }

        var missing = HealthFields.Where(field => health[field] is null || Text(health[field]) is "").ToList();
        if (missing.Count > 0)
        {
            problems.Add("missing " + string.Join(", ", missing));
        }

        if (health["version_status"] is not null && !string.Equals(Text(health["version_status"]), "active", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add($"version_status is {Describe(health["version_status"])}, expected \"active\"");
        }

        return problems;
    }

    /// <summary>Problems with the web app's latest revision: not ready, not healthy, or not provisioned.</summary>
    /// <param name="app">The container app (<c>GET {AZURE_RESOURCE_WEB_ID}</c>).</param>
    /// <param name="revision">Its latest revision (<c>GET .../revisions/{latestRevisionName}</c>), or null when there is none.</param>
    public static IReadOnlyList<string> RevisionProblems(JsonObject app, JsonObject? revision)
    {
        var latest = Text(app["properties"]?["latestRevisionName"]);
        if (latest is null || revision is null)
        {
            return ["the web app has no revision yet"];
        }

        var problems = new List<string>();
        var ready = Text(app["properties"]?["latestReadyRevisionName"]);
        if (ready != latest)
        {
            problems.Add($"latest revision {latest} is not ready yet (the ready revision is {ready ?? "none"})");
        }

        var health = Text(revision["properties"]?["healthState"]);
        if (health != "Healthy")
        {
            problems.Add($"latest revision {latest} is {health ?? "of unknown health"} (running state {Text(revision["properties"]?["runningState"]) ?? "unknown"})");
        }

        var provisioning = Text(revision["properties"]?["provisioningState"]);
        if (provisioning is not null && provisioning != "Provisioned")
        {
            problems.Add($"latest revision {latest} is {provisioning}");
        }

        return problems;
    }

    /// <summary>The registry's pull role for a managed identity: Repository Reader under ABAC permissions, AcrPull otherwise.</summary>
    public static string RegistryPullRole(JsonObject registry) =>
        Text(registry["properties"]?["roleAssignmentMode"]) == "AbacRepositoryPermissions" ? RepositoryReaderRole : AcrPullRole;

    /// <summary>
    /// Problems with the registry settings managed-identity pulls need: the registry must accept ARM-audience tokens
    /// (<c>azureADAuthenticationAsArmPolicy</c> enabled), or Container Apps' registry credential fails with 401.
    /// </summary>
    public static IReadOnlyList<string> RegistryProblems(JsonObject registry)
    {
        var policies = registry["properties"]?["policies"] as JsonObject ?? [];
        var armPolicy = policies.FirstOrDefault(pair => pair.Key.Equals("azureADAuthenticationAsArmPolicy", StringComparison.OrdinalIgnoreCase)).Value;
        var status = Text(armPolicy?["status"]) ?? "not reported";
        return string.Equals(status, "enabled", StringComparison.OrdinalIgnoreCase)
            ? []
            : [$"{Text(registry["name"]) ?? "the registry"} does not accept ARM-audience tokens (azureADAuthenticationAsArmPolicy is {status})"];
    }

    /// <summary>The four roles of the web app's identity (D9), with the registry's pull role.</summary>
    public static IReadOnlyList<RoleExpectation> WebRoles(string projectId, string registryId, string applicationInsightsId, string pullRole) =>
    [
        new(AgentConsumerRole, projectId),
        new(FoundryUserRole, AccountScope(projectId)),
        new(pullRole, registryId),
        new(MetricsPublisherRole, applicationInsightsId),
    ];

    /// <summary>
    /// True when an assignment at <paramref name="assignmentScope"/> applies to <paramref name="resourceId"/>: the same
    /// scope or one of its parents (resource group, subscription, root). Resource IDs compare case-insensitively.
    /// </summary>
    public static bool Covers(string assignmentScope, string resourceId)
    {
        var scope = assignmentScope.Trim().TrimEnd('/');
        var target = resourceId.Trim().TrimEnd('/');
        return scope.Length == 0
            || target.Equals(scope, StringComparison.OrdinalIgnoreCase)
            || target.StartsWith(scope + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The expected roles that no grant provides at their scope or above.</summary>
    public static IReadOnlyList<RoleExpectation> MissingRoles(IEnumerable<RoleExpectation> expected, IReadOnlyCollection<RoleGrant> grants) =>
    [
        .. expected.Where(role => !grants.Any(grant =>
            grant.Role.Equals(role.Role, StringComparison.OrdinalIgnoreCase) && Covers(grant.Scope, role.Scope))),
    ];

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static string Describe(JsonNode? node) => node is null ? "missing" : node.ToJsonString();

    [GeneratedRegex(@"^contoso-travel-[0-9]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex EnvironmentPattern();

    [GeneratedRegex(@"^rg-contoso-travel-[0-9]{6}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ResourceGroupPattern();
}
