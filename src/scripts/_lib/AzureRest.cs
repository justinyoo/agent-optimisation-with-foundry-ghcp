// Azure REST calls for the file-based apps in src/scripts: `#:include _lib/AzureRest.cs` with the Azure.Identity
// `#:package` directive, next to _common/ConsoleOutput.cs and _common/Cli.cs.
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;

namespace ContosoTravel.Scripts;

/// <summary>The Azure CLI account the apps call Azure with: <c>az account show</c>.</summary>
/// <param name="SubscriptionId">The subscription ID.</param>
/// <param name="SubscriptionName">The subscription name.</param>
/// <param name="TenantId">The subscription's tenant, used for every token.</param>
public sealed record AzureAccount(string SubscriptionId, string SubscriptionName, string TenantId);

/// <summary>One HTTP response: status, body, and the parsed JSON when the body is JSON.</summary>
/// <param name="Status">The HTTP status, or 0 when no response arrived (network error or timeout).</param>
/// <param name="Json">The parsed body, or null when it is empty or not JSON.</param>
/// <param name="Text">The body text, or the network error message when <paramref name="Status"/> is 0.</param>
/// <param name="RetryAfter">The <c>Retry-After</c> header as a delay, when present.</param>
public sealed partial record RestResponse(int Status, JsonNode? Json, string Text, TimeSpan? RetryAfter)
{
    /// <summary>True for a 2xx status.</summary>
    public bool IsSuccess => Status is >= 200 and <= 299;

    /// <summary>The body as a JSON object, or an empty object.</summary>
    public JsonObject Object => Json as JsonObject ?? [];

    /// <summary>A one-line description for messages: the status and the service's error code and message (never headers or tokens).</summary>
    public string Describe()
    {
        if (Status == 0)
        {
            return $"no response ({Text})";
        }

        var error = Json?["error"];
        var code = error is JsonObject ? Value(error["code"]) : null;
        var message = error is JsonObject ? Value(error["message"]) : Value(error) ?? Value(Json?["message"]);
        var detail = string.Join(": ", new[] { code, message }.Where(part => !string.IsNullOrWhiteSpace(part)));
        if (detail.Length == 0)
        {
            detail = Text.ReplaceLineEndings(" ").Trim();
        }

        if (detail.Length > 400)
        {
            detail = detail[..400] + "...";
        }

        // Service messages often name the caller's object ID or the subscription; recordings must not show them.
        detail = GuidPattern().Replace(detail, "<id>");
        return detail.Length == 0 ? $"HTTP {Status}" : $"HTTP {Status} {detail}";

        static string? Value(JsonNode? node) =>
            node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();
}

/// <summary>
/// Calls Azure Resource Manager, the Foundry project data plane, and other Azure REST APIs with tokens of the signed-in
/// Azure CLI account (then the Azure Developer CLI account), like the <c>az rest</c> calls and the Python
/// <c>AzureCliCredential</c> the session scripts used. Tokens are cached per scope and never written anywhere.
/// </summary>
public sealed class AzureRest : IDisposable
{
    /// <summary>The Azure Resource Manager endpoint.</summary>
    public const string Arm = "https://management.azure.com";

    /// <summary>Token scope for Azure Resource Manager.</summary>
    public const string ArmScope = "https://management.azure.com/.default";

    /// <summary>Token scope for Foundry project endpoints (<c>FOUNDRY_PROJECT_ENDPOINT</c>).</summary>
    public const string FoundryScope = "https://ai.azure.com/.default";

    private readonly TokenCredential credential;
    private readonly HttpClient http;
    private readonly int signInExitCode;
    private readonly ConcurrentDictionary<string, AccessToken> tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim tokenLock = new(1, 1);

    /// <summary>Creates a client for <paramref name="credential"/>.</summary>
    /// <param name="credential">Gets the tokens.</param>
    /// <param name="signInExitCode">The exit code of the <see cref="ScriptException"/> thrown when no token can be had.</param>
    /// <param name="timeout">The timeout of each request; 60 seconds when null.</param>
    public AzureRest(TokenCredential credential, int signInExitCode = 4, TimeSpan? timeout = null)
    {
        this.credential = credential ?? throw new ArgumentNullException(nameof(credential));
        this.signInExitCode = signInExitCode;
        http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("contoso-travel-scripts", "1.0"));
    }

    /// <summary>
    /// A client for <paramref name="tenantId"/> that uses the Azure CLI sign-in and falls back to the Azure Developer
    /// CLI sign-in when the Azure CLI is not signed in.
    /// </summary>
    public static AzureRest ForTenant(string? tenantId, int signInExitCode = 4)
    {
        var timeout = TimeSpan.FromMinutes(1);
        TokenCredential credential = new ChainedTokenCredential(
            new AzureCliCredential(new AzureCliCredentialOptions { TenantId = tenantId, ProcessTimeout = timeout }),
            new AzureDeveloperCliCredential(new AzureDeveloperCliCredentialOptions { TenantId = tenantId, ProcessTimeout = timeout }));
        return new AzureRest(credential, signInExitCode);
    }

    /// <summary>Sends a GET request; <paramref name="scope"/> null sends it without a token.</summary>
    public Task<RestResponse> GetAsync(string url, string? scope, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, url, scope, body: null, cancellationToken);

    /// <summary>Sends a POST request with a JSON body.</summary>
    public Task<RestResponse> PostAsync(string url, string? scope, JsonNode body, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Post, url, scope, body, cancellationToken);

    /// <summary>Gets a JSON object, or throws a <see cref="ScriptException"/> describing the failure.</summary>
    public async Task<JsonObject> GetObjectAsync(string url, string scope, CancellationToken cancellationToken)
    {
        var response = await GetAsync(url, scope, cancellationToken).ConfigureAwait(false);
        return response.IsSuccess && response.Json is JsonObject json
            ? json
            : throw new ScriptException($"GET {Display(url)} failed: {response.Describe()}");
    }

    /// <summary>Gets every <c>value</c> item of an Azure list API, following <c>nextLink</c>.</summary>
    public async Task<List<JsonObject>> GetListAsync(string url, string scope, CancellationToken cancellationToken)
    {
        var items = new List<JsonObject>();
        for (var page = 0; url is { Length: > 0 } && page < 50; page++)
        {
            var json = await GetObjectAsync(url, scope, cancellationToken).ConfigureAwait(false);
            items.AddRange((json["value"] as JsonArray ?? []).OfType<JsonObject>());
            url = json["nextLink"] is JsonValue next && next.GetValueKind() == JsonValueKind.String ? next.GetValue<string>() : "";
        }

        return items;
    }

    /// <summary>The object ID (<c>oid</c> claim) of the signed-in user or service principal, from its Azure Resource Manager token.</summary>
    public async Task<string?> SignedInObjectIdAsync(CancellationToken cancellationToken)
    {
        var token = await TokenAsync(ArmScope, cancellationToken).ConfigureAwait(false);
        return TokenClaims.ObjectId(token.Token);
    }

    /// <summary>A token for <paramref name="scope"/>, reused until five minutes before it expires.</summary>
    /// <exception cref="ScriptException">No credential could sign in.</exception>
    public async Task<AccessToken> TokenAsync(string scope, CancellationToken cancellationToken)
    {
        if (tokens.TryGetValue(scope, out var cached) && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5))
        {
            return cached;
        }

        await tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (tokens.TryGetValue(scope, out cached) && cached.ExpiresOn > DateTimeOffset.UtcNow.AddMinutes(5))
            {
                return cached;
            }

            var token = await credential.GetTokenAsync(new TokenRequestContext([scope]), cancellationToken).ConfigureAwait(false);
            tokens[scope] = token;
            return token;
        }
        catch (AuthenticationFailedException ex)
        {
            var reason = ex.Message.ReplaceLineEndings(" ");
            throw new ScriptException(
                $"Could not get an Azure token for {scope.Replace("/.default", "", StringComparison.Ordinal)}: {(reason.Length > 300 ? reason[..300] + "..." : reason)} "
                + "Sign in first: az login --use-device-code (and azd auth login).",
                signInExitCode);
        }
        finally
        {
            tokenLock.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        http.Dispose();
        tokenLock.Dispose();
    }

    // The URL without its query string, for messages.
    private static string Display(string url) => url.Split('?')[0];

    private async Task<RestResponse> SendAsync(HttpMethod method, string url, string? scope, JsonNode? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, url);
        if (scope is not null)
        {
            var token = await TokenAsync(scope, cancellationToken).ConfigureAwait(false);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        try
        {
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return new RestResponse((int)response.StatusCode, ParseJson(text), text, RetryAfter(response));
        }
        catch (HttpRequestException ex)
        {
            return new RestResponse(0, null, ex.Message, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new RestResponse(0, null, $"timed out after {http.Timeout.TotalSeconds:0} seconds", null);
        }
    }

    private static JsonNode? ParseJson(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
        {
            return delta;
        }

        return header?.Date is { } date ? date - DateTimeOffset.UtcNow : null;
    }
}

/// <summary>Signs in through the Azure CLI, the way the session scripts check it.</summary>
public static class AzureLogin
{
    /// <summary>
    /// Runs <c>az account show</c> for <paramref name="subscription"/> (a name or ID; the default subscription when
    /// null) without changing the CLI's default subscription.
    /// </summary>
    /// <exception cref="ScriptException">The CLI is not signed in or cannot see the subscription; the exit code is <paramref name="exitCode"/>.</exception>
    public static async Task<AzureAccount> ShowAsync(string? subscription, int exitCode, CancellationToken cancellationToken)
    {
        List<string> arguments = ["account", "show", "-o", "json"];
        if (!string.IsNullOrWhiteSpace(subscription))
        {
            arguments.AddRange(["--subscription", subscription]);
        }

        var result = await Cli.RunAsync("az", arguments, new CliOptions { Timeout = TimeSpan.FromMinutes(1) }, cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            var message = result.FailureMessage();
            throw new ScriptException(
                message.Contains("az login", StringComparison.OrdinalIgnoreCase)
                    ? $"{message} Sign in first: az login --use-device-code"
                    : $"{message} Check the subscription name or ID, or sign in with an account that can use it: az login --use-device-code",
                exitCode);
        }

        var account = result.ParseJson() as JsonObject ?? [];
        return new AzureAccount(Text(account, "id"), Text(account, "name"), Text(account, "tenantId"));

        static string Text(JsonObject json, string name) =>
            json[name] is JsonValue value && value.GetValueKind() == JsonValueKind.String
                ? value.GetValue<string>()
                : throw new ScriptException($"az account show did not return '{name}'.");
    }

    /// <summary>Runs <c>azd auth login --check-status</c>.</summary>
    /// <exception cref="ScriptException">azd is not signed in; the exit code is <paramref name="exitCode"/>.</exception>
    public static async Task EnsureAzdSignedInAsync(int exitCode, CancellationToken cancellationToken)
    {
        var result = await Cli.RunAsync("azd", ["auth", "login", "--check-status", "--no-prompt"], new CliOptions { Timeout = TimeSpan.FromMinutes(1) }, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw new ScriptException("Sign in first: azd auth login", exitCode);
        }
    }
}

/// <summary>Reads claims from a JWT access token without validating it (it came straight from the credential).</summary>
public static class TokenClaims
{
    /// <summary>The <c>oid</c> claim, or null when the token is not a JWT with one.</summary>
    public static string? ObjectId(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
            var claims = JsonNode.Parse(Convert.FromBase64String(payload)) as JsonObject;
            return claims?["oid"] is JsonValue oid && oid.GetValueKind() == JsonValueKind.String ? oid.GetValue<string>() : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}
