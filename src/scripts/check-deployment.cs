#!/usr/bin/env dotnet
#:package Azure.Identity
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _lib/AzureRest.cs
#:include _lib/AgentEndpoint.cs
#:include _lib/Preflight.cs
#:include _lib/DeploymentChecks.cs

// Read-only checks of the selected session environment after `azd up`: the port of scripts/03-check.sh for the azd up
// infrastructure. scripts/03-check and the postup hook run it. Checks, in this order (exit code in brackets):
// resource-group and environment naming guards [2], the five model deployments [9], the hosted agent's live version
// [10], the portal's /api/health and its schema [3], the latest web revision [12], the web identity's four roles by
// name at their scopes [4], the registry's ARM-audience token policy and permissions mode [11], the Foundry project
// identity's Foundry User [5] and Monitoring Reader [6], the presenter's Foundry Project Manager [7] and Monitoring
// Reader [8], and the trace query of the last 24 hours [13]. Creates, changes, and deletes nothing.
//
//   dotnet run --file src/scripts/check-deployment.cs [-- --verbose]
//
// stderr: failed checks with their fix, then "Deployment validation: READY for <group>." or "... NOT READY."; --verbose
// also shows passing checks and their details. stdout: one JSON line {"ready", "environment", "resource_group",
// "exit_code", "failed", "checks"}. The exit code is the code of the first failed check above, 0 when READY, and 1 for
// sign-in or other failures.
using System.Collections.Concurrent;
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var verboseOption = new Option<bool>("--verbose") { Description = "Also show passing checks and their details." };
var command = new RootCommand(
    "Checks the selected session environment: model deployments, the hosted agent, the portal, its identity and "
    + "registry, the roles Agent Insights needs, and recent traces. Read-only. Prints READY or NOT READY.")
{
    verboseOption,
};
command.SetAction((parseResult, cancellationToken) => DeploymentCheck.RunAsync(parseResult.GetValue(verboseOption), cancellationToken));

var parsed = command.Parse(args);
if (parsed.Action is ParseErrorAction)
{
    foreach (var error in parsed.Errors)
    {
        ConsoleOutput.Error(error.Message);
    }

    Console.Error.WriteLine("Run with --help to see the options.");
    return 2;
}

return await ConsoleOutput.RunAsync(cancellationToken => parsed.InvokeAsync(
    new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
    cancellationToken));

/// <summary>A check's name in the result, its title for people, and the exit code when it fails.</summary>
internal sealed record CheckInfo(string Name, string Title, int ExitCode);

/// <summary>The outcome of one check.</summary>
internal sealed record Check(CheckInfo Info, IReadOnlyList<string> Problems, string? Summary, string? Fix, JsonObject Details, IReadOnlyList<string> Warnings)
{
    public bool Ok => Problems.Count == 0;

    public static Check Pass(CheckInfo info, string summary, JsonObject? details = null, IReadOnlyList<string>? warnings = null) =>
        new(info, [], summary, null, details ?? [], warnings ?? []);

    public static Check Fail(CheckInfo info, IReadOnlyList<string> problems, string? fix, JsonObject? details = null) =>
        new(info, problems, null, fix, details ?? [], []);
}

/// <summary>A check that cannot continue: a missing azd value or a failed Azure call.</summary>
internal sealed class CheckFailure(string message, string? fix = null) : Exception(message)
{
    public string? Fix { get; } = fix;
}

internal static class DeploymentCheck
{
    private const string AgentName = "contoso-travel";
    private const string ProvisionFix = "Provision the environment first: azd provision";
    private const string TraceQuery =
        "union traces, requests, dependencies | where timestamp > ago(24h) | summarize count() by itemType | order by itemType asc";

    public static async Task<int> RunAsync(bool verbose, CancellationToken cancellationToken)
    {
        var environment = AzdEnv.Current;
        var resourceGroup = environment.Require("AZURE_RESOURCE_GROUP");
        var environmentName = environment.Name ?? environment.TryGet("AZURE_ENV_NAME");
        var naming = NamingCheck(environmentName, resourceGroup);
        if (!naming.Ok)
        {
            return Report([naming], environmentName, resourceGroup, verbose);
        }

        var account = await AzureLogin.ShowAsync(environment.Require("AZURE_SUBSCRIPTION_ID"), exitCode: 1, cancellationToken);
        using var azure = AzureRest.ForTenant(account.TenantId, signInExitCode: 1);
        var presenter = await azure.SignedInObjectIdAsync(cancellationToken);
        var context = new Context(environment, azure, account.SubscriptionId, resourceGroup, presenter, cancellationToken);
        ConsoleOutput.Info($"Checking {resourceGroup} ({environmentName})...");

        (CheckInfo Info, Func<Context, CheckInfo, Task<Check>> Run)[] checks =
        [
            (new("model-deployments", "Model deployments", 9), ModelDeploymentsAsync),
            (new("agent", "Hosted agent", 10), AgentAsync),
            (new("web-health", "Web health", 3), WebHealthAsync),
            (new("web-revision", "Web revision", 12), WebRevisionAsync),
            (new("web-identity", "Web identity", 4), WebIdentityAsync),
            (new("registry", "Container registry", 11), RegistryAsync),
            (new("project-foundry-user", "Foundry project identity", 5), (context, info) => RoleCheckAsync(
                context, info, context.ProjectPrincipal, DeploymentChecks.FoundryUserRole, context.AccountId, "AZURE_AI_PROJECT_ID",
                "Foundry project identity is missing Foundry User at account scope; Agent Insights cannot run reliably")),
            (new("project-monitoring-reader", "Foundry project identity", 6), (context, info) => RoleCheckAsync(
                context, info, context.ProjectPrincipal, DeploymentChecks.MonitoringReaderRole, context.ApplicationInsightsId, "AZURE_APPLICATION_INSIGHTS_RESOURCE_ID",
                "Foundry project identity is missing Monitoring Reader on Application Insights")),
            (new("presenter-project-manager", "Presenter", 7), (context, info) => RoleCheckAsync(
                context, info, Task.FromResult(context.Presenter), DeploymentChecks.ProjectManagerRole, context.AccountId, "AZURE_AI_PROJECT_ID",
                "Presenter is missing Foundry Project Manager at account scope, which Hosted Agent Insights requires")),
            (new("presenter-monitoring-reader", "Presenter", 8), (context, info) => RoleCheckAsync(
                context, info, Task.FromResult(context.Presenter), DeploymentChecks.MonitoringReaderRole, context.ApplicationInsightsId, "AZURE_APPLICATION_INSIGHTS_RESOURCE_ID",
                "Presenter is missing Monitoring Reader on Application Insights")),
            (new("traces", "Traces", 13), TracesAsync),
        ];
        var results = await Task.WhenAll(checks.Select(check => GuardAsync(check.Info, check.Run, context)));
        return Report([naming, .. results], environmentName, resourceGroup, verbose);
    }

    private static Check NamingCheck(string? environmentName, string resourceGroup)
    {
        var info = new CheckInfo("environment", "Environment", 2);
        List<string> problems = [];
        if (!DeploymentChecks.IsSessionResourceGroup(resourceGroup))
        {
            problems.Add($"Unsafe or protected resource group: {resourceGroup}");
        }

        if (environmentName is not null && !DeploymentChecks.IsSessionEnvironment(environmentName))
        {
            problems.Add($"Environment {environmentName} is not a session environment (contoso-travel-NNNNNN)");
        }

        return problems.Count == 0
            ? Check.Pass(info, $"{environmentName} uses {resourceGroup}.")
            : Check.Fail(info, problems, "Select a session environment: azd env select contoso-travel-NNNNNN");
    }

    // A check that cannot continue reports why instead of stopping the others.
    private static async Task<Check> GuardAsync(CheckInfo info, Func<Context, CheckInfo, Task<Check>> run, Context context)
    {
        try
        {
            return await run(context, info);
        }
        catch (CheckFailure failure)
        {
            return Check.Fail(info, [failure.Message], failure.Fix);
        }
        catch (ScriptException ex)
        {
            return Check.Fail(info, [ex.Message], fix: null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Check.Fail(info, [$"{ex.GetType().Name}: {ex.Message}"], fix: null);
        }
    }

    private static async Task<Check> ModelDeploymentsAsync(Context context, CheckInfo info)
    {
        var accountId = Require(context.AccountId, "AZURE_AI_PROJECT_ID");
        var deployments = await context.Azure.GetListAsync($"{AzureRest.Arm}{accountId}/deployments?api-version=2025-06-01", AzureRest.ArmScope, context.Cancellation);
        var details = new JsonObject
        {
            ["deployments"] = new JsonArray([.. deployments.Select(deployment => (JsonNode?)new JsonObject
            {
                ["name"] = Text(deployment["name"]),
                ["state"] = Text(deployment["properties"]?["provisioningState"]),
                ["capacity"] = deployment["sku"]?["capacity"]?.DeepClone(),
                ["model"] = Text(deployment["properties"]?["model"]?["name"]),
                ["version"] = Text(deployment["properties"]?["model"]?["version"]),
            })]),
        };
        var problems = DeploymentChecks.ModelDeploymentProblems(deployments);
        return problems.Count == 0
            ? Check.Pass(info, $"all {Preflight.CoreModels.Count} succeeded ({string.Join(", ", Preflight.CoreModels.Select(model => model.Name))}).", details)
            : Check.Fail(info, problems, "Create them: azd provision (or scripts/02-setup with the same --suffix).", details);
    }

    private static async Task<Check> AgentAsync(Context context, CheckInfo info)
    {
        string? live = null;
        try
        {
            var endpoint = Require(context.Environment.TryGet("FOUNDRY_PROJECT_ENDPOINT"), "FOUNDRY_PROJECT_ENDPOINT").TrimEnd('/');
            var response = await context.Azure.GetAsync($"{endpoint}/agents/{AgentName}?api-version=v1", AzureRest.FoundryScope, context.Cancellation);
            if (response.Status == 404)
            {
                return Check.Fail(info, [$"{AgentName} does not exist yet"], $"Deploy it: azd deploy {AgentName}");
            }

            if (!response.IsSuccess || response.Json is not JsonObject agent)
            {
                return Check.Fail(info, [$"could not read {AgentName}: {response.Describe()}"], "Check your role on the Foundry project (Foundry Project Manager).");
            }

            (live, var selector) = AgentEndpoint.LiveVersion(agent);
            var latest = AgentEndpoint.LatestVersion(agent);
            var liveStatus = AgentEndpoint.LatestStatus(agent);
            if (live is not null && live != latest)
            {
                var version = await context.Azure.GetAsync(
                    $"{endpoint}/agents/{AgentName}/versions/{Uri.EscapeDataString(live)}?api-version=v1", AzureRest.FoundryScope, context.Cancellation);
                liveStatus = version.Status == 404 ? "missing" : Text(version.Object["status"]) ?? version.Describe();
            }

            var details = new JsonObject
            {
                ["live_version"] = live,
                ["live_status"] = liveStatus,
                ["live_selector"] = selector,
                ["latest_version"] = latest,
                ["latest_status"] = AgentEndpoint.LatestStatus(agent),
            };
            return string.Equals(liveStatus, "active", StringComparison.OrdinalIgnoreCase)
                ? Check.Pass(info, $"{AgentName} version {live} is live and active (latest {latest}).", details)
                : Check.Fail(info, [$"live version {live ?? "none"} is {liveStatus ?? "unknown"}"],
                    "Check it with: azd ai agent show; switch the portal to an active version with scripts/11-promote go-live.", details);
        }
        finally
        {
            context.LiveVersion.TrySetResult(live);
        }
    }

    private static async Task<Check> WebHealthAsync(Context context, CheckInfo info)
    {
        var url = Require(context.Environment.TryGet("WEB_URL"), "WEB_URL").TrimEnd('/') + "/api/health";
        var response = await context.Azure.GetAsync(url, scope: null, context.Cancellation);
        var details = new JsonObject { ["url"] = url, ["status"] = response.Status };
        if (response.Status != 200)
        {
            var reason = response.Json?["error"] is JsonValue error ? $": {error}" : response.Status == 0 ? $": {response.Describe()}" : "";
            var app = context.Environment.TryGet("AZURE_RESOURCE_WEB_ID") is { } webId ? DeploymentChecks.ResourceName(webId) : "web";
            return Check.Fail(info, [$"/api/health returned HTTP {response.Status}{reason}"],
                $"Read the portal logs: az containerapp logs show -n {app} -g {context.ResourceGroup}", details);
        }

        var problems = DeploymentChecks.HealthProblems(response.Json);
        if (problems.Count > 0)
        {
            return Check.Fail(info, [$"/api/health does not match the portal schema: {string.Join("; ", problems)}"],
                "Deploy the portal: azd deploy web", details);
        }

        var health = (JsonObject)response.Json!;
        foreach (var field in new[] { "active_version", "model", "configuration" })
        {
            details[field] = health[field]?.DeepClone();
        }

        List<string> warnings = [];
        var live = await context.LiveVersion.Task;
        if (live is not null && Text(health["active_version"]) is { } active && active != live)
        {
            warnings.Add($"the portal reports active version {active}, but the agent endpoint serves {live}");
        }

        return Check.Pass(info, $"/api/health is ok (active version {Text(health["active_version"])}, model {Text(health["model"])}).", details, warnings);
    }

    private static async Task<Check> WebRevisionAsync(Context context, CheckInfo info)
    {
        var app = await context.WebApp;
        var latest = Text(app["properties"]?["latestRevisionName"]);
        JsonObject? revision = null;
        if (latest is not null)
        {
            revision = await context.Azure.GetObjectAsync(
                $"{AzureRest.Arm}{context.WebId}/revisions/{Uri.EscapeDataString(latest)}?api-version=2024-03-01", AzureRest.ArmScope, context.Cancellation);
        }

        var details = new JsonObject
        {
            ["latest_revision"] = latest,
            ["health_state"] = Text(revision?["properties"]?["healthState"]),
            ["running_state"] = Text(revision?["properties"]?["runningState"]),
        };
        var problems = DeploymentChecks.RevisionProblems(app, revision);
        return problems.Count == 0
            ? Check.Pass(info, $"{latest} is Healthy ({Text(details["running_state"])}).", details)
            : Check.Fail(info, problems, "Deploy the portal again: azd deploy web", details);
    }

    private static async Task<Check> WebIdentityAsync(Context context, CheckInfo info)
    {
        var app = await context.WebApp;
        if (Text(app["identity"]?["principalId"]) is not { } principal)
        {
            return Check.Fail(info, ["Web Container App is missing its system-assigned managed identity"], "Provision it again: azd provision");
        }

        var projectId = Require(context.ProjectId, "AZURE_AI_PROJECT_ID");
        var insightsId = Require(context.ApplicationInsightsId, "AZURE_APPLICATION_INSIGHTS_RESOURCE_ID");
        var registry = await context.Registry;
        var expected = DeploymentChecks.WebRoles(projectId, context.RegistryId!, insightsId, DeploymentChecks.RegistryPullRole(registry));
        var missing = DeploymentChecks.MissingRoles(expected, await context.GrantsAsync(principal));
        var details = new JsonObject
        {
            ["roles"] = new JsonArray([.. expected.Select(role => (JsonNode?)$"{role.Role} on {DeploymentChecks.ResourceName(role.Scope)}")]),
        };
        return missing.Count == 0
            ? Check.Pass(info, $"has {string.Join(", ", expected.Select(role => role.Role))}.", details)
            : Check.Fail(info, [.. missing.Select(role => $"Web identity is missing {role.Role} on {DeploymentChecks.ResourceName(role.Scope)}")],
                "Provision again so the web-roles module assigns them: azd provision", details);
    }

    private static async Task<Check> RegistryAsync(Context context, CheckInfo info)
    {
        var registry = await context.Registry;
        var name = Text(registry["name"]) ?? DeploymentChecks.ResourceName(context.RegistryId!);
        var mode = Text(registry["properties"]?["roleAssignmentMode"]) ?? "LegacyRegistryPermissions";
        var pullRole = DeploymentChecks.RegistryPullRole(registry);
        var details = new JsonObject { ["name"] = name, ["role_assignment_mode"] = mode, ["pull_role"] = pullRole };
        var problems = DeploymentChecks.RegistryProblems(registry);
        return problems.Count == 0
            ? Check.Pass(info, $"{name} accepts ARM-audience tokens ({mode}, pull role {pullRole}).", details)
            : Check.Fail(info, problems,
                $"The web app's managed identity cannot pull images until it does: az acr config authentication-as-arm update -r {name} --status enabled",
                details);
    }

    private static async Task<Check> RoleCheckAsync(
        Context context, CheckInfo info, Task<string?> principalTask, string role, string? scope, string scopeVariable, string message)
    {
        scope = Require(scope, scopeVariable);
        var principal = await principalTask ?? throw new CheckFailure($"{info.Title} has no principal ID to check");
        var missing = DeploymentChecks.MissingRoles([new RoleExpectation(role, scope)], await context.GrantsAsync(principal));
        return missing.Count == 0
            ? Check.Pass(info, $"has {role} on {DeploymentChecks.ResourceName(scope)}.")
            : Check.Fail(info, [message], "Provision again so the platform-roles module assigns it: azd provision");
    }

    private static async Task<Check> TracesAsync(Context context, CheckInfo info)
    {
        var insightsId = Require(context.ApplicationInsightsId, "AZURE_APPLICATION_INSIGHTS_RESOURCE_ID");
        var response = await context.Azure.PostAsync(
            $"{AzureRest.Arm}{insightsId}/query?api-version=2018-04-20", AzureRest.ArmScope, new JsonObject { ["query"] = TraceQuery }, context.Cancellation);
        if (!response.IsSuccess)
        {
            return Check.Fail(info, [$"could not query Application Insights: {response.Describe()}"],
                "The presenter needs Monitoring Reader on Application Insights (see the presenter checks).");
        }

        var counts = new JsonObject();
        foreach (var row in (response.Json?["tables"]?[0]?["rows"] as JsonArray ?? []).OfType<JsonArray>())
        {
            if (row.Count >= 2 && Text(row[0]) is { } itemType && row[1] is JsonValue count && count.GetValueKind() == JsonValueKind.Number)
            {
                counts[itemType] = count.GetValue<long>();
            }
        }

        IReadOnlyList<string> warnings = counts.Count == 0
            ? ["no traces, requests, or dependencies in the last 24 hours yet; telemetry arrives a few minutes after the first request"]
            : [];
        var summary = counts.Count == 0
            ? "the query works; nothing arrived in the last 24 hours yet."
            : "last 24 hours: " + string.Join(", ", counts.Select(pair => $"{pair.Value} {pair.Key}")) + ".";
        return Check.Pass(info, summary, new JsonObject { ["last_24_hours"] = counts }, warnings);
    }

    private static int Report(IReadOnlyList<Check> checks, string? environmentName, string resourceGroup, bool verbose)
    {
        foreach (var check in checks)
        {
            if (!check.Ok)
            {
                Console.Error.WriteLine($"  FAIL  {check.Info.Title}: {string.Join("; ", check.Problems)}." + (check.Fix is null ? "" : $" {check.Fix}"));
            }
            else if (verbose)
            {
                Console.Error.WriteLine($"  OK    {check.Info.Title}: {check.Summary}");
            }

            foreach (var warning in check.Warnings)
            {
                Console.Error.WriteLine($"  WARN  {check.Info.Title}: {warning}.");
            }

            if (verbose && check.Details.Count > 0)
            {
                Console.Error.WriteLine("        " + check.Details.ToJsonString(ContosoJson.Options));
            }
        }

        var failed = checks.Where(check => !check.Ok).ToList();
        var exitCode = failed.Count == 0 ? 0 : failed[0].Info.ExitCode;
        ConsoleOutput.Result(new JsonObject
        {
            ["ready"] = failed.Count == 0,
            ["environment"] = environmentName,
            ["resource_group"] = resourceGroup,
            ["exit_code"] = exitCode,
            ["failed"] = new JsonArray([.. failed.Select(check => (JsonNode?)check.Info.Name)]),
            ["checks"] = new JsonArray([.. checks.Select(check => (JsonNode?)new JsonObject
            {
                ["name"] = check.Info.Name,
                ["ok"] = check.Ok,
                ["exit_code"] = check.Info.ExitCode,
                ["summary"] = check.Summary,
                ["problems"] = new JsonArray([.. check.Problems.Select(problem => (JsonNode?)problem)]),
                ["fix"] = check.Fix,
                ["warnings"] = new JsonArray([.. check.Warnings.Select(warning => (JsonNode?)warning)]),
                ["details"] = check.Details.DeepClone(),
            })]),
        });

        Console.Error.WriteLine(failed.Count == 0 ? $"Deployment validation: READY for {resourceGroup}." : "Deployment validation: NOT READY.");
        return exitCode;
    }

    private static string Require(string? value, string variable) =>
        value ?? throw new CheckFailure($"{variable} is not set in the azd environment", ProvisionFix);

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    /// <summary>The azd values and the lookups several checks share, each fetched once.</summary>
    private sealed class Context
    {
        private readonly ConcurrentDictionary<string, Lazy<Task<string>>> roleNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<RoleGrant>>>> grants = new(StringComparer.OrdinalIgnoreCase);
        private readonly Lazy<Task<JsonObject>> webApp;
        private readonly Lazy<Task<JsonObject>> registry;
        private readonly Lazy<Task<string?>> projectPrincipal;

        public Context(AzdEnv environment, AzureRest azure, string subscriptionId, string resourceGroup, string? presenter, CancellationToken cancellation)
        {
            Environment = environment;
            Azure = azure;
            SubscriptionId = subscriptionId;
            ResourceGroup = resourceGroup;
            Presenter = presenter;
            Cancellation = cancellation;
            ProjectId = environment.TryGet("AZURE_AI_PROJECT_ID")
                ?? (environment.TryGet("AZURE_AI_ACCOUNT_NAME") is { } accountName && environment.TryGet("AZURE_AI_PROJECT_NAME") is { } projectName
                    ? $"/subscriptions/{subscriptionId}/resourceGroups/{resourceGroup}/providers/Microsoft.CognitiveServices/accounts/{accountName}/projects/{projectName}"
                    : null);
            AccountId = ProjectId is null ? null : DeploymentChecks.AccountScope(ProjectId);
            ApplicationInsightsId = environment.TryGet("AZURE_APPLICATION_INSIGHTS_RESOURCE_ID");
            RegistryId = environment.TryGet("AZURE_CONTAINER_REGISTRY_RESOURCE_ID");
            WebId = environment.TryGet("AZURE_RESOURCE_WEB_ID");
            webApp = new(() => GetAsync(Require(WebId, "AZURE_RESOURCE_WEB_ID"), "2024-03-01"));
            registry = new(() => GetAsync(Require(RegistryId, "AZURE_CONTAINER_REGISTRY_RESOURCE_ID"), "2025-11-01"));
            projectPrincipal = new(async () =>
                Text((await GetAsync(Require(ProjectId, "AZURE_AI_PROJECT_ID"), "2025-06-01"))["identity"]?["principalId"]));
        }

        public AzdEnv Environment { get; }

        public AzureRest Azure { get; }

        public string SubscriptionId { get; }

        public string ResourceGroup { get; }

        public string? Presenter { get; }

        public CancellationToken Cancellation { get; }

        public string? ProjectId { get; }

        public string? AccountId { get; }

        public string? ApplicationInsightsId { get; }

        public string? RegistryId { get; }

        public string? WebId { get; }

        public Task<JsonObject> WebApp => webApp.Value;

        public Task<JsonObject> Registry => registry.Value;

        public Task<string?> ProjectPrincipal => projectPrincipal.Value;

        // The agent check always completes it (null when unknown); the portal check compares it with /api/health.
        public TaskCompletionSource<string?> LiveVersion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Every role assignment of a principal in the subscription, at any scope, with role names resolved.
        public Task<IReadOnlyList<RoleGrant>> GrantsAsync(string principalId) =>
            grants.GetOrAdd(principalId, id => new Lazy<Task<IReadOnlyList<RoleGrant>>>(() => FetchGrantsAsync(id))).Value;

        private async Task<IReadOnlyList<RoleGrant>> FetchGrantsAsync(string principalId)
        {
            var filter = Uri.EscapeDataString($"principalId eq '{principalId}'");
            var assignments = await Azure.GetListAsync(
                $"{AzureRest.Arm}/subscriptions/{SubscriptionId}/providers/Microsoft.Authorization/roleAssignments?api-version=2022-04-01&$filter={filter}",
                AzureRest.ArmScope,
                Cancellation);
            var result = new List<RoleGrant>();
            foreach (var assignment in assignments)
            {
                if (Text(assignment["properties"]?["roleDefinitionId"]) is { } definition && Text(assignment["properties"]?["scope"]) is { } scope)
                {
                    result.Add(new RoleGrant(await RoleNameAsync(definition), scope));
                }
            }

            return result;
        }

        private Task<string> RoleNameAsync(string definitionId) =>
            roleNames.GetOrAdd(definitionId, id => new Lazy<Task<string>>(async () =>
                Text((await GetAsync(id, "2022-04-01"))["properties"]?["roleName"]) ?? id)).Value;

        private Task<JsonObject> GetAsync(string resourceId, string apiVersion) =>
            Azure.GetObjectAsync($"{AzureRest.Arm}{resourceId}?api-version={apiVersion}", AzureRest.ArmScope, Cancellation);
    }
}
