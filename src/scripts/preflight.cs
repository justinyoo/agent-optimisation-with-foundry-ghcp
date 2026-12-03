#!/usr/bin/env dotnet
#:package Azure.Identity
#:package System.CommandLine
#:package YamlDotNet
#:project ../agent/ContosoTravel.Agent.Tools/ContosoTravel.Agent.Tools.csproj
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _lib/AzureRest.cs
#:include _lib/Preflight.cs
#:include _lib/PyYaml.cs

// Read-only readiness check before setup creates anything: toolchain, Azure CLI and azd sign-in, the subscription, and
// for the chosen region the model catalog, deployment SKUs, the fine-tuning capability, and remaining quota for the
// five model deployments. It also stops a subscription that runs on credits from building the images remotely: ACR Tasks
// don't run on free credits, so azure.yaml must set remoteBuild: false there. The port of the heredoc Python in
// scripts/preflight.sh; scripts/preflight and the preprovision hook run it. Creates and changes nothing (not even the
// Azure CLI's default subscription).
//
//   dotnet run --file src/scripts/preflight.cs -- --subscription <name-or-id> --location eastus2 [--output FILE] [--verbose]
//
// stdout: one JSON line {"ready", "location", "missing_core_models", "advanced_ready", "image_builds", "warnings", "output"}.
// stderr: "Preflight: READY in <region>." or the problems and "Preflight: NOT READY in <region>."; --verbose adds the
// redacted report. --output writes the full report (with subscription and principal IDs) for the private
// .azure/<environment>/ folder. Exit codes as preflight.sh: 0 READY, 2 bad arguments or no subscription/location,
// 3 missing commands, 5 NOT READY (a core model is unavailable, or a subscription on credits would build the images
// remotely), 1 any other failure (sign-in, Azure errors).
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;

var subscriptionOption = new Option<string>("--subscription")
{
    Description = "Subscription name or ID (default: CONTOSO_SUBSCRIPTION, then AZURE_SUBSCRIPTION_ID).",
    HelpName = "name-or-id",
};
var locationOption = new Option<string>("--location")
{
    Description = "Azure region (default: CONTOSO_LOCATION, then AZURE_LOCATION).",
    HelpName = "region",
};
var outputOption = new Option<string>("--output")
{
    Description = "Also write the full report, including subscription and principal IDs, to this JSON file.",
    HelpName = "file",
};
var verboseOption = new Option<bool>("--verbose") { Description = "Print the redacted report." };
var command = new RootCommand(
    "Checks the toolchain, sign-in, subscription, and the region's model catalog and quota for the five model "
    + "deployments before setup, and that a subscription on credits builds the images locally. Read-only. Prints READY "
    + "or NOT READY; exits 5 when a core model is unavailable or the images can't build remotely.")
{
    subscriptionOption,
    locationOption,
    outputOption,
    verboseOption,
};
command.SetAction((parseResult, cancellationToken) => PreflightApp.RunAsync(
    parseResult.GetValue(subscriptionOption),
    parseResult.GetValue(locationOption),
    parseResult.GetValue(outputOption),
    parseResult.GetValue(verboseOption),
    cancellationToken));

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

internal static class PreflightApp
{
    private const string ApiVersion = "2025-06-01";
    private const string SubscriptionApiVersion = "2022-12-01";

    // The session's command-line tools; python3, node, and npx are no longer needed.
    private static readonly string[] Toolchain = ["git", "az", "azd", "dotnet"];

    public static async Task<int> RunAsync(string? subscription, string? location, string? output, bool verbose, CancellationToken cancellationToken)
    {
        subscription = FirstValue(subscription, "CONTOSO_SUBSCRIPTION", "AZURE_SUBSCRIPTION_ID");
        location = FirstValue(location, "CONTOSO_LOCATION", "AZURE_LOCATION");
        if (subscription is null || location is null)
        {
            Console.Error.WriteLine("Set CONTOSO_SUBSCRIPTION and CONTOSO_LOCATION, or pass --subscription and --location.");
            return 2;
        }

        var missing = Toolchain.Where(name => Cli.Resolve(name) is null).ToList();
        if (missing.Count > 0)
        {
            Console.Error.WriteLine($"Missing commands: {string.Join(' ', missing)}. Rebuild the dev container.");
            return 3;
        }

        var account = await AzureLogin.ShowAsync(subscription, exitCode: 1, cancellationToken);
        await AzureLogin.EnsureAzdSignedInAsync(exitCode: 1, cancellationToken);
        using var azure = AzureRest.ForTenant(account.TenantId, signInExitCode: 1);
        var principalId = await azure.SignedInObjectIdAsync(cancellationToken);

        ConsoleOutput.Info($"Checking the model catalog and quota in {location}...");
        var regionUrl = $"{AzureRest.Arm}/subscriptions/{account.SubscriptionId}/providers/Microsoft.CognitiveServices/locations/{Uri.EscapeDataString(location)}";
        var catalog = azure.GetListAsync($"{regionUrl}/models?api-version={ApiVersion}", AzureRest.ArmScope, cancellationToken);
        var usages = azure.GetListAsync($"{regionUrl}/usages?api-version={ApiVersion}", AzureRest.ArmScope, cancellationToken);
        var subscriptionResource = azure.GetObjectAsync(
            $"{AzureRest.Arm}/subscriptions/{account.SubscriptionId}?api-version={SubscriptionApiVersion}", AzureRest.ArmScope, cancellationToken);
        var target = new PreflightTarget(account.SubscriptionId, account.SubscriptionName, principalId, location, DateTimeOffset.UtcNow);
        var report = Preflight.Report(target, await catalog, await usages);
        var policies = (await subscriptionResource)["subscriptionPolicies"] as JsonObject;
        var buildsRemotely = Preflight.BuildsRemotely(ReadManifest());
        var imageBuildProblem = Preflight.ImageBuildProblem(policies, buildsRemotely);
        report["image_builds"] = new JsonObject
        {
            ["remote"] = buildsRemotely,
            ["offer"] = policies?["quotaId"]?.DeepClone(),
            ["spending_limit"] = policies?["spendingLimit"]?.DeepClone(),
            ["ready"] = imageBuildProblem is null,
        };

        if (verbose)
        {
            ConsoleOutput.Info(Preflight.Redact(report).ToJsonString(ContosoJson.Indented));
            foreach (var problem in Preflight.Problems(report, "advanced_models"))
            {
                ConsoleOutput.Warn(problem);
            }
        }

        string? outputPath = null;
        if (!string.IsNullOrWhiteSpace(output))
        {
            outputPath = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            await File.WriteAllTextAsync(outputPath, report.ToJsonString(ContosoJson.Indented) + "\n", new UTF8Encoding(false), cancellationToken);
        }

        var ready = report["core_ready"]!.GetValue<bool>() && imageBuildProblem is null;
        ConsoleOutput.Result(new JsonObject
        {
            ["ready"] = ready,
            ["location"] = location,
            ["missing_core_models"] = report["missing_core_models"]!.DeepClone(),
            ["advanced_ready"] = Preflight.Problems(report, "advanced_models").Count == 0,
            ["image_builds"] = buildsRemotely ? "remote" : "local",
            ["warnings"] = report["warnings"]!.DeepClone(),
            ["output"] = outputPath,
        });

        if (ready)
        {
            ConsoleOutput.Info($"Preflight: READY in {location}.");
            return 0;
        }

        foreach (var problem in Preflight.Problems(report).Append(imageBuildProblem).OfType<string>())
        {
            Console.Error.WriteLine($"  {problem}");
        }

        Console.Error.WriteLine($"Preflight: NOT READY in {location}.");
        if (outputPath is not null)
        {
            Console.Error.WriteLine($"Details: {outputPath}");
        }

        return 5;
    }

    private static string? FirstValue(string? value, params string[] variables) =>
        !string.IsNullOrWhiteSpace(value)
            ? value
            : variables.Select(Environment.GetEnvironmentVariable).FirstOrDefault(variable => !string.IsNullOrWhiteSpace(variable));

    // The repository's azure.yaml, whose docker.remoteBuild settings say where the images build.
    private static JsonObject ReadManifest() =>
        PyYaml.Load(File.ReadAllText(Path.Combine(RepositoryPaths.FindRoot(), "azure.yaml"), Encoding.UTF8)) as JsonObject ?? [];
}
