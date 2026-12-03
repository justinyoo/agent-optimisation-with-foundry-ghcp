using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class PreflightTests
{
    private static readonly PreflightTarget Target = new("sub-id", "sub-name", "principal-id", "eastus2", DateTimeOffset.UnixEpoch);

    [Fact]
    public void Report_NeedsCatalogVersionSkuAndQuota_AndKeepsTheFineTuneCheckOptional()
    {
        JsonObject[] catalog =
        [
            Model("gpt-5.4", "2026-03-05", ["GlobalStandard"]),
            Model("gpt-5.4-mini", "2026-03-17", ["GlobalStandard", "Standard"]),
            Model("gpt-5.4-mini", "2026-03-17", ["Standard"], lifecycle: "Deprecated"),
            Model("gpt-4.1-mini", "2025-04-14", ["Standard"], capabilities: new JsonObject { ["globalFineTune"] = "false" }),
            Model("gpt-5.6-sol", "2026-07-09", ["GlobalStandard"], lifecycle: "Preview"),
            Model("model-router", "2025-05-19", ["GlobalStandard"]),
        ];
        JsonObject[] usages =
        [
            Usage("OpenAI.GlobalStandard.gpt-5.4", current: 1, limit: 300),
            Usage("OpenAI.GlobalStandard.gpt-5.4-mini", current: 0, limit: 300),
            Usage("OpenAI.GlobalStandard.gpt4.1-mini", current: 0, limit: 1000),
            Usage("OpenAI.GlobalStandard.ModelRouter", current: 0, limit: 300),
            Usage("OpenAI.GlobalStandard.gpt-5.6-sol", current: 0, limit: 500),
            Usage("OpenAI.GlobalStandard.gpt4.1-mini-finetune", current: 0, limit: 50),
        ];

        var report = Preflight.Report(Target, catalog, usages);

        Assert.False(report["core_ready"]!.GetValue<bool>());
        Assert.Equal(["gpt-5.4", "gpt-4.1-mini", "model-router"], Strings(report["missing_core_models"]));
        Assert.Equal(["GlobalStandard", "Standard"], Strings(report["core_models"]!["gpt-5.4-mini"]!["catalog"]!["skus"]));
        Assert.True(report["core_models"]!["insights-judge"]!["available"]!.GetValue<bool>());
        Assert.False(report["advanced_models"]!["gpt-4.1-mini-fine-tuning"]!["available"]!.GetValue<bool>());
        Assert.Equal(
            ["gpt-5.4 has insufficient remaining quota", "insights-judge 2026-07-09 lifecycle is Preview"],
            Strings(report["warnings"]));
        Assert.Equal(
            [
                "gpt-5.4: quota OpenAI.GlobalStandard.gpt-5.4 has 299 left in eastus2; it needs 300.",
                "gpt-4.1-mini: gpt-4.1-mini 2025-04-14 has no GlobalStandard SKU in eastus2.",
                "model-router: model-router 2025-11-18 is not in the eastus2 model catalog.",
            ],
            Preflight.Problems(report));
        Assert.Equal(["gpt-4.1-mini-fine-tuning: gpt-4.1-mini 2025-04-14 has no GlobalStandard SKU in eastus2."], Preflight.Problems(report, "advanced_models"));
        var redacted = Preflight.Redact(report);
        Assert.Equal("<redacted>", redacted["subscription_id"]!.GetValue<string>());
        Assert.Equal("<redacted>", redacted["principal_id"]!.GetValue<string>());
        Assert.Equal("sub-id", report["subscription_id"]!.GetValue<string>());
    }

    [Fact]
    public void CoreModels_MatchTheModelDeploymentsTheInfrastructureCreates()
    {
        var parameters = JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryPaths.FindRoot(), "infra", "main.parameters.json")))!;
        var deployed = (parameters["parameters"]!["deployments"]!["value"] as JsonArray)!.Select(deployment =>
            $"{deployment!["name"]} {deployment["model"]!["name"]} {deployment["model"]!["version"]} {deployment["sku"]!["name"]} {deployment["sku"]!["capacity"]}");

        Assert.Equal(
            deployed,
            Preflight.CoreModels.Select(model => $"{model.Name} {model.CatalogName} {model.Version} {model.Sku} {model.MinimumRemaining}"));
    }

    [Theory]
    [InlineData("EnterpriseAgreement_2014-09-01", "Off", false)]
    [InlineData("PayAsYouGo_2014-09-01", "Off", false)]
    [InlineData("MSDN_2014-09-01", "On", true)]
    [InlineData("FreeTrial_2014-09-01", "On", true)]
    [InlineData("Sponsored_2016-01-01", "Off", true)]
    public void RunsOnCredits_ReadsTheSpendingLimitAndTheOffer(string offer, string spendingLimit, bool credits) =>
        Assert.Equal(credits, Preflight.RunsOnCredits(new JsonObject { ["quotaId"] = offer, ["spendingLimit"] = spendingLimit }));

    [Fact]
    public void ImageBuildProblem_StopsRemoteBuildsOnCredits_AndTheRepositoryBuildsRemotely()
    {
        var credits = new JsonObject { ["quotaId"] = "FreeTrial_2014-09-01", ["spendingLimit"] = "On" };
        var paid = new JsonObject { ["quotaId"] = "PayAsYouGo_2014-09-01", ["spendingLimit"] = "Off" };
        var manifest = (JsonObject)PyYaml.Load(File.ReadAllText(Path.Combine(RepositoryPaths.FindRoot(), "azure.yaml")))!;
        var local = new JsonObject { ["services"] = new JsonObject { ["web"] = new JsonObject { ["docker"] = new JsonObject { ["remoteBuild"] = false } } } };

        Assert.True(Preflight.BuildsRemotely(manifest));
        Assert.False(Preflight.BuildsRemotely(local));
        Assert.Null(Preflight.ImageBuildProblem(paid, buildsRemotely: true));
        Assert.Null(Preflight.ImageBuildProblem(credits, buildsRemotely: false));
        var problem = Preflight.ImageBuildProblem(credits, buildsRemotely: true);
        Assert.StartsWith("Image builds: this subscription runs on credits (offer FreeTrial_2014-09-01, spending limit On)", problem, StringComparison.Ordinal);
        Assert.Contains("Set remoteBuild: false for both services in azure.yaml", problem, StringComparison.Ordinal);
    }

    private static JsonObject Model(string name, string version, string[] skus, string lifecycle = "GenerallyAvailable", JsonObject? capabilities = null) => new()
    {
        ["model"] = new JsonObject
        {
            ["name"] = name,
            ["version"] = version,
            ["lifecycleStatus"] = lifecycle,
            ["skus"] = new JsonArray([.. skus.Select(sku => (JsonNode?)new JsonObject { ["name"] = sku })]),
            ["capabilities"] = capabilities ?? [],
        },
    };

    private static JsonObject Usage(string name, double current, double limit) => new()
    {
        ["name"] = new JsonObject { ["value"] = name, ["localizedValue"] = name },
        ["currentValue"] = current,
        ["limit"] = limit,
        ["unit"] = "Count",
    };

    private static string[] Strings(JsonNode? array) => [.. (array as JsonArray)!.Select(item => item!.GetValue<string>())];
}
