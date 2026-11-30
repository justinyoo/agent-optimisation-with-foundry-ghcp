using ContosoTravel.Web.Core;
using Xunit;

namespace ContosoTravel.Tests.Web;

public class AgentRuntimeResolverTests
{
    private static readonly RuntimeDefaults Defaults = new("contoso-travel", "gpt-5.4", "baseline", "unknown");

    // Ported from test_active_agent_details_resolves_latest_selector in src/web/tests/test_web.py.
    [Fact]
    public async Task ResolveAsync_ResolvesLatestSelector()
    {
        var catalog = new FakeAgentCatalog(
            new AgentRecordInfo("enabled", "2", [new TrafficRule("@latest", 100)]),
            new AgentVersionInfo("active", FakeAgentCatalog.None, FakeAgentCatalog.None));

        var runtime = await AgentRuntimeResolver.ResolveAsync(catalog, Defaults, TestContext.Current.CancellationToken);

        Assert.Equal("2", runtime.ActiveVersion);
        Assert.Equal(["contoso-travel:2"], catalog.VersionRequests);
    }

    [Theory]
    [InlineData("1", 100, "1")]
    [InlineData("1", 50, "3")]
    [InlineData(null, 100, "3")]
    public void ActiveVersion_TakesTheRuleWithAllTraffic(string? ruleVersion, int traffic, string expected)
    {
        Assert.Equal(expected, AgentRuntimeResolver.ActiveVersion("3", [new TrafficRule(ruleVersion, traffic)]));
    }

    [Fact]
    public void ActiveVersion_IsTheLatestWithoutRules()
    {
        Assert.Equal("3", AgentRuntimeResolver.ActiveVersion("3", []));
    }

    [Fact]
    public async Task ResolveAsync_ReadsMetadataThenEnvironmentThenSettings()
    {
        var catalog = new FakeAgentCatalog(
            new AgentRecordInfo("enabled", "4", [new TrafficRule("3", 100)]),
            new AgentVersionInfo(
                "active",
                new Dictionary<string, string> { ["model"] = "gpt-5.4-mini", ["instruction_sha"] = "" },
                new Dictionary<string, string>
                {
                    ["AZURE_AI_MODEL_DEPLOYMENT_NAME"] = "model-router",
                    ["CONTOSO_CONFIGURATION"] = "cand_opt_local-mini",
                    ["CONTOSO_INSTRUCTION_SHA"] = "",
                }));

        var runtime = await AgentRuntimeResolver.ResolveAsync(catalog, Defaults, TestContext.Current.CancellationToken);

        // Empty values fall through to the portal's settings.
        Assert.Equal(new AgentRuntime("contoso-travel", "enabled", "3", "4", "active", "gpt-5.4-mini", "cand_opt_local-mini", "unknown"), runtime);
        Assert.Equal(["contoso-travel:3"], catalog.VersionRequests);
    }
}

public class AgentRuntimeServiceTests
{
    private static readonly RuntimeDefaults Defaults = new("contoso-travel", "gpt-5.4", "baseline", "unknown");

    [Fact]
    public async Task GetAsync_ReusesALookupUntilItExpiresOrIsRefreshed()
    {
        var catalog = new FakeAgentCatalog(
            new AgentRecordInfo("enabled", "1", []),
            new AgentVersionInfo("active", FakeAgentCatalog.None, FakeAgentCatalog.None));
        var clock = new ManualClock();
        var service = new AgentRuntimeService(catalog, Defaults, clock);
        var cancellation = TestContext.Current.CancellationToken;

        await service.GetAsync(cancellationToken: cancellation);
        clock.Advance(AgentRuntimeService.CacheDuration - TimeSpan.FromSeconds(1));
        await service.GetAsync(cancellationToken: cancellation);
        Assert.Equal(1, catalog.AgentRequests);

        await service.GetAsync(refresh: true, cancellation);
        Assert.Equal(2, catalog.AgentRequests);

        clock.Advance(AgentRuntimeService.CacheDuration);
        await service.GetAsync(cancellationToken: cancellation);
        Assert.Equal(3, catalog.AgentRequests);
    }

    [Fact]
    public async Task TryGetAsync_ReturnsTheErrorInsteadOfThrowing()
    {
        var catalog = new FakeAgentCatalog(
            new AgentRecordInfo("enabled", "1", []),
            new AgentVersionInfo("active", FakeAgentCatalog.None, FakeAgentCatalog.None))
        {
            Failure = new InvalidOperationException("403 Forbidden"),
        };
        var service = new AgentRuntimeService(catalog, Defaults, new ManualClock());

        var lookup = await service.TryGetAsync(refresh: true, TestContext.Current.CancellationToken);

        Assert.Null(lookup.Runtime);
        Assert.Equal("403 Forbidden", lookup.Error?.Message);
    }
}

internal sealed class FakeAgentCatalog(AgentRecordInfo agent, AgentVersionInfo versionInfo) : IAgentCatalog
{
    public static IReadOnlyDictionary<string, string> None { get; } = new Dictionary<string, string>();

    public List<string> VersionRequests { get; } = [];

    public int AgentRequests { get; private set; }

    public Exception? Failure { get; init; }

    public Task<AgentRecordInfo> GetAgentAsync(string agentName, CancellationToken cancellationToken)
    {
        AgentRequests++;
        return Failure is null ? Task.FromResult(agent) : Task.FromException<AgentRecordInfo>(Failure);
    }

    public Task<AgentVersionInfo> GetVersionAsync(string agentName, string version, CancellationToken cancellationToken)
    {
        VersionRequests.Add($"{agentName}:{version}");
        return Task.FromResult(versionInfo);
    }
}

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
