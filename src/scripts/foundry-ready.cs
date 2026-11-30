#!/usr/bin/env dotnet
#:package Azure.Identity
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs
#:include _common/Cli.cs
#:include _common/AzdEnv.cs
#:include _lib/AzureRest.cs
#:include _lib/RetryPolicy.cs

// Waits until the Foundry project's data plane accepts the signed-in principal after provisioning: new projects and
// new role assignments take minutes to settle, and the first agent deploy fails until they do. Lists the project's
// agents (one item, read-only) and retries 401/403/404/409/429/5xx and connection failures with backoff (5 s doubling to
// 30 s, honoring Retry-After) until --timeout. The postprovision hook runs it; it replaces the Python wait loop in
// scripts/02-setup.sh.
//
//   dotnet run --file src/scripts/foundry-ready.cs [-- --endpoint <FOUNDRY_PROJECT_ENDPOINT>] [--timeout 600]
//
// stdout: one JSON line {"ready", "endpoint", "attempts", "elapsed_seconds", "status", "error"}; progress on stderr.
// Exit codes: 0 ready, 1 a non-retryable answer (for example 400), 2 no endpoint, 3 still not ready at the timeout,
// 4 not signed in.
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Diagnostics;
using System.Text.Json.Nodes;
using ContosoTravel.Scripts;

var endpointOption = new Option<string>("--endpoint")
{
    Description = "Foundry project endpoint (default: FOUNDRY_PROJECT_ENDPOINT from the azd environment).",
    HelpName = "url",
};
var timeoutOption = new Option<int>("--timeout")
{
    Description = "Seconds to keep retrying before giving up.",
    HelpName = "seconds",
    DefaultValueFactory = _ => 600,
};
var command = new RootCommand(
    "Waits until the Foundry project data plane accepts the signed-in principal after provisioning or new role "
    + "assignments. Read-only. Exits 3 when it is still not ready at the timeout.")
{
    endpointOption,
    timeoutOption,
};
command.SetAction((parseResult, cancellationToken) => FoundryReady.RunAsync(
    parseResult.GetValue(endpointOption), parseResult.GetValue(timeoutOption), cancellationToken));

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

internal static class FoundryReady
{
    public static async Task<int> RunAsync(string? endpoint, int timeoutSeconds, CancellationToken cancellationToken)
    {
        if (timeoutSeconds < 0)
        {
            throw new ScriptException("--timeout must be zero or more seconds.", exitCode: 2);
        }

        var environment = AzdEnv.Current;
        endpoint = (string.IsNullOrWhiteSpace(endpoint) ? environment.Require("FOUNDRY_PROJECT_ENDPOINT") : endpoint).TrimEnd('/');
        var account = await AzureLogin.ShowAsync(environment.TryGet("AZURE_SUBSCRIPTION_ID"), exitCode: 4, cancellationToken);
        using var azure = AzureRest.ForTenant(account.TenantId, signInExitCode: 4);

        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        var policy = RetryPolicy.Default;
        var clock = Stopwatch.StartNew();
        ConsoleOutput.Info($"Waiting for the Foundry project data plane at {endpoint} (up to {Format(timeout)})...");
        for (var attempt = 1; ; attempt++)
        {
            var response = await azure.GetAsync($"{endpoint}/agents?api-version=v1&limit=1", AzureRest.FoundryScope, cancellationToken);
            if (response.IsSuccess)
            {
                ConsoleOutput.Info($"Foundry project data plane ready after attempt {attempt} ({Format(clock.Elapsed)}).");
                ConsoleOutput.Result(Result(true, endpoint, attempt, clock.Elapsed, response));
                return 0;
            }

            if (!RetryPolicy.IsRetryable(response.Status))
            {
                ConsoleOutput.Error($"The Foundry project data plane answered {response.Describe()}; this does not clear up by waiting.");
                ConsoleOutput.Result(Result(false, endpoint, attempt, clock.Elapsed, response));
                return 1;
            }

            var remaining = timeout - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                ConsoleOutput.Error(
                    $"The Foundry project data plane is still not ready after {Format(clock.Elapsed)} ({attempt} attempts): {response.Describe().TrimEnd('.')}. "
                    + "Check your roles on the Foundry project, then run this again.");
                ConsoleOutput.Result(Result(false, endpoint, attempt, clock.Elapsed, response));
                return 3;
            }

            var delay = policy.NextDelay(attempt, response.RetryAfter, remaining);
            ConsoleOutput.Info(
                $"Foundry project data plane not ready ({response.Describe()}); retrying in {delay.TotalSeconds:0} s "
                + $"(attempt {attempt}, {Format(clock.Elapsed)} of {Format(timeout)}).");
            await Task.Delay(delay, cancellationToken);
        }
    }

    private static JsonObject Result(bool ready, string endpoint, int attempts, TimeSpan elapsed, RestResponse response) => new()
    {
        ["ready"] = ready,
        ["endpoint"] = endpoint,
        ["attempts"] = attempts,
        ["elapsed_seconds"] = Math.Round(elapsed.TotalSeconds, 1),
        ["status"] = response.Status,
        ["error"] = ready ? null : response.Describe(),
    };

    private static string Format(TimeSpan span) => $"{(int)span.TotalMinutes}:{span.Seconds:00}";
}
