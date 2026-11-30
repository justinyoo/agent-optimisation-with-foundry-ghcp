using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class DeploymentChecksTests
{
    private const string Group = "/subscriptions/s/resourceGroups/rg-contoso-travel-123456";
    private const string Account = Group + "/providers/Microsoft.CognitiveServices/accounts/cog-x";
    private const string Project = Account + "/projects/contoso-travel-123456";
    private const string Registry = Group + "/providers/Microsoft.ContainerRegistry/registries/crx";
    private const string Insights = Group + "/providers/Microsoft.Insights/components/appi-x";

    [Theory]
    [InlineData("rg-contoso-travel-123456", "contoso-travel-123456", true)]
    [InlineData("rg-travel-concierge", "contoso-travel-123456", false)]
    [InlineData("rg-contoso-travel-1234567", "contoso-travel-123456", false)]
    [InlineData("rg-contoso-travel-123456\n", "contoso-travel-123456", false)]
    [InlineData("rg-contoso-travel-123456", "travel-123456", false)]
    public void NamingGuards_AcceptOnlyGeneratedSessionNames(string group, string environment, bool accepted) =>
        Assert.Equal(accepted, DeploymentChecks.IsSessionResourceGroup(group) && DeploymentChecks.IsSessionEnvironment(environment));

    [Fact]
    public void ModelDeploymentProblems_NameEveryDeploymentThatIsMissingOrNotSucceeded()
    {
        JsonObject[] deployments =
        [
            Deployment("gpt-5.4", "Failed"),
            Deployment("gpt-5.4-mini", "Succeeded"),
            Deployment("model-router", "Creating"),
            Deployment("insights-judge", "Succeeded"),
            Deployment("contoso-student", "Succeeded"),
        ];

        Assert.Equal(
            ["gpt-5.4 is Failed", "gpt-4.1-mini is missing", "model-router is Creating"],
            DeploymentChecks.ModelDeploymentProblems(deployments));
    }

    [Fact]
    public void HealthProblems_AcceptThePortalSchemaAndNameWhatDiffers()
    {
        var portal = JsonNode.Parse("""
            {"status": "ok", "agent": "contoso-travel", "state": "enabled", "active_version": "3", "latest_version": "3",
             "version_status": "active", "model": "gpt-5.4", "configuration": "baseline", "instruction_sha": "cdf515fca30d"}
            """)!.AsObject();
        var spike = JsonNode.Parse("""{"status": "ok", "runtime": ".NET 11.0.0", "identity": {"credential": "DefaultAzureCredential"}}""");
        var failedVersion = portal.DeepClone().AsObject();
        failedVersion["status"] = "degraded";
        failedVersion["version_status"] = "failed";
        failedVersion["model"] = "";

        Assert.Empty(DeploymentChecks.HealthProblems(portal));
        Assert.Equal(
            ["missing agent, state, active_version, latest_version, version_status, model, configuration, instruction_sha"],
            DeploymentChecks.HealthProblems(spike));
        Assert.Equal(
            ["status is \"degraded\", expected \"ok\"", "missing model", "version_status is \"failed\", expected \"active\""],
            DeploymentChecks.HealthProblems(failedVersion));
        Assert.Equal(["the response is not a JSON object"], DeploymentChecks.HealthProblems(JsonNode.Parse("[]")));
    }

    [Fact]
    public void MissingRoles_MatchRoleNamesAtTheScopeOrAParent_WithTheRegistrysPullRole()
    {
        var abacRegistry = JsonNode.Parse("""{"name": "crx", "properties": {"roleAssignmentMode": "AbacRepositoryPermissions"}}""")!.AsObject();
        var expected = DeploymentChecks.WebRoles(Project, Registry, Insights, DeploymentChecks.RegistryPullRole(abacRegistry));
        RoleGrant[] grants =
        [
            new("foundry agent consumer", Project.ToUpperInvariant()),
            new("Foundry User", Group),
            new("AcrPull", Registry),
            new("Monitoring Metrics Publisher", Project),
        ];

        var missing = DeploymentChecks.MissingRoles(expected, grants);

        Assert.Equal(
            [new RoleExpectation("Container Registry Repository Reader", Registry), new RoleExpectation("Monitoring Metrics Publisher", Insights)],
            missing);
        Assert.Equal(Account, DeploymentChecks.AccountScope(Project));
        Assert.False(DeploymentChecks.Covers(Project, Account));
        Assert.True(DeploymentChecks.Covers("/", Insights));
    }

    [Fact]
    public void RevisionAndRegistryProblems_ReportUnreadyRevisionsAndRegistriesWithoutArmTokens()
    {
        var app = JsonNode.Parse("""{"properties": {"latestRevisionName": "web--2", "latestReadyRevisionName": "web--1"}}""")!.AsObject();
        var revision = JsonNode.Parse("""{"properties": {"healthState": "Unhealthy", "runningState": "Failed", "provisioningState": "Provisioned"}}""")!.AsObject();
        var registry = JsonNode.Parse("""{"name": "crx", "properties": {"policies": {"azureADAuthenticationAsArmPolicy": {"status": "disabled"}}}}""")!.AsObject();

        Assert.Equal(
            ["latest revision web--2 is not ready yet (the ready revision is web--1)", "latest revision web--2 is Unhealthy (running state Failed)"],
            DeploymentChecks.RevisionProblems(app, revision));
        Assert.Equal(["crx does not accept ARM-audience tokens (azureADAuthenticationAsArmPolicy is disabled)"], DeploymentChecks.RegistryProblems(registry));
        Assert.Equal(DeploymentChecks.AcrPullRole, DeploymentChecks.RegistryPullRole(registry));
    }

    [Theory]
    [InlineData("""{"agent_version": "@latest", "traffic_percentage": 100}""", "3", "@latest")]
    [InlineData("""{"agent_version": "2", "traffic_percentage": 100}""", "2", "2")]
    [InlineData("""{"agent_version": "2", "traffic_percentage": 50}""", "3", null)]
    public void LiveVersion_FollowsTheRuleThatGetsAllTraffic(string rule, string live, string? selector)
    {
        var agent = JsonNode.Parse(
            """{"versions": {"latest": {"version": "3", "status": "active"}}, "agent_endpoint": {"version_selector": {"version_selection_rules": ["""
            + rule + "]}}}")!.AsObject();

        Assert.Equal((live, selector), AgentEndpoint.LiveVersion(agent));
        Assert.Equal(("3", null), AgentEndpoint.LiveVersion(JsonNode.Parse("""{"versions": {"latest": {"version": "3"}}}""")!.AsObject()));
    }

    [Fact]
    public void SkippedChecks_AcceptCommaSeparatedOrRepeatedNames_AndRejectTheNamingGuardOrTypos()
    {
        Assert.Empty(DeploymentChecks.SkippedChecks(null));
        Assert.Equal(["agent", "traces", "web-health"], DeploymentChecks.SkippedChecks(["traces, web-health", "agent", "traces"]).Order(StringComparer.Ordinal));

        var guard = Assert.Throws<ScriptException>(() => DeploymentChecks.SkippedChecks(["traces,environment"]));
        Assert.Equal(2, guard.ExitCode);
        Assert.StartsWith("Cannot skip environment. Skip any of model-deployments, agent, web-health,", guard.Message);
        Assert.Equal(2, Assert.Throws<ScriptException>(() => DeploymentChecks.SkippedChecks(["trace"])).ExitCode);
    }

    [Fact]
    public void CanSettle_OnlyWhenEveryFailedCheckClearsUpAfterADeploy()
    {
        Assert.True(DeploymentChecks.CanSettle([DeploymentChecks.Check("agent"), DeploymentChecks.Check("web-health"), DeploymentChecks.Check("web-revision")]));
        Assert.False(DeploymentChecks.CanSettle([DeploymentChecks.Check("web-health"), DeploymentChecks.Check("web-identity")]));
        Assert.False(DeploymentChecks.CanSettle([DeploymentChecks.Check("model-deployments")]));
        Assert.False(DeploymentChecks.CanSettle([DeploymentChecks.EnvironmentCheck]));
        Assert.False(DeploymentChecks.CanSettle([]));
    }

    [Fact]
    public void Outcome_TurnsTraceProblemsIntoWarnings_SoTracesNeverFailTheCheck()
    {
        var (problems, warnings) = DeploymentChecks.Outcome(
            DeploymentChecks.Check("traces"), ["could not query Application Insights: HTTP 403 Forbidden."], "The presenter needs Monitoring Reader.");

        Assert.Empty(problems);
        Assert.Equal(["could not query Application Insights: HTTP 403 Forbidden. The presenter needs Monitoring Reader"], warnings);

        (problems, warnings) = DeploymentChecks.Outcome(DeploymentChecks.Check("agent"), ["live version 1 is failed"], "Check it.");

        Assert.Equal(["live version 1 is failed"], problems);
        Assert.Empty(warnings);
    }

    private static JsonObject Deployment(string name, string state) =>
        new() { ["name"] = name, ["properties"] = new JsonObject { ["provisioningState"] = state } };
}
