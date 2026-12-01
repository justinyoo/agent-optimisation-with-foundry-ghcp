// Foundry project access for the file-based apps in src/scripts: `#:include _common/Foundry.cs` next to
// ConsoleOutput.cs, Cli.cs, and AzdEnv.cs, plus `#:package Azure.AI.Projects` and `#:package Azure.Identity` (and
// `#:package OpenAI` in apps that use OpenAI.Evals.EvaluationClient). The test project leaves this file out because it
// needs the Azure SDK.
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.AI.Projects;
using Azure.Identity;

namespace ContosoTravel.Scripts;

/// <summary>Creates Foundry project clients and reads their protocol (raw JSON) results.</summary>
/// <remarks>
/// <para>
/// The typed SDK models carry fewer properties than the service sends (an Insights run has no <c>error</c>, and eval
/// output items exist only as JSON), so everything the apps print or save comes from the response JSON of protocol
/// methods and raw pages. That JSON keeps the keys and key order that the Python scripts wrote from
/// <c>model.as_dict()</c>. Typed models are used for request bodies only; bodies built by hand are
/// <see cref="JsonObject"/>s, which need no reflection in the trimmed file-based apps.
/// </para>
/// <para>
/// The SDK sends the <c>Foundry-Features</c> preview header with every request (also for the OpenAI evals calls of
/// <c>ProjectOpenAIClient</c>), so no preview policy is needed.
/// </para>
/// </remarks>
public static class Foundry
{
    /// <summary>The Azure CLI sign-in, like the Python scripts' <c>AzureCliCredential</c>; the session scripts require <c>az login</c>.</summary>
    /// <remarks>
    /// Azure.Identity stops <c>az account get-access-token</c> after 13 seconds by default, which a busy Windows machine
    /// can exceed ("Azure CLI authentication timed out."), so this waits up to a minute, like <c>AzureRest.ForTenant</c>.
    /// </remarks>
    public static AzureCliCredential Credential { get; } = new(new AzureCliCredentialOptions { ProcessTimeout = TimeSpan.FromMinutes(1) });

    /// <summary>A project client whose requests are logged to stderr when <c>CONTOSO_HTTP_LOG=1</c>.</summary>
    public static AIProjectClient CreateProjectClient(string endpoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpoint);
        var options = new AIProjectClientOptions();
        options.AddPolicy(new RequestLogPolicy(), PipelinePosition.PerTry);
        return new AIProjectClient(new Uri(endpoint), Credential, options);
    }

    /// <summary>
    /// The project endpoint, like the Python scripts: <paramref name="argument"/>, else the
    /// <c>FOUNDRY_PROJECT_ENDPOINT</c> environment variable, else that azd value. Null when none is set.
    /// </summary>
    public static string? Endpoint(string? argument = null) =>
        NonEmpty(argument) ?? NonEmpty(Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")) ?? AzdEnv.Current.TryGet("FOUNDRY_PROJECT_ENDPOINT");

    /// <summary>Request options that carry <paramref name="cancellationToken"/> into a protocol call.</summary>
    public static RequestOptions Options(CancellationToken cancellationToken) => new() { CancellationToken = cancellationToken };

    /// <summary>The response body of a protocol call as a JSON object.</summary>
    /// <exception cref="JsonException">The body is not a JSON object.</exception>
    public static JsonObject Object(ClientResult result) => Object(result.GetRawResponse());

    /// <summary>A response body as a JSON object.</summary>
    /// <exception cref="JsonException">The body is not a JSON object.</exception>
    public static JsonObject Object(PipelineResponse response) =>
        JsonNode.Parse(response.Content.ToMemory().Span) as JsonObject ?? throw new JsonException("The response body is not a JSON object.");

    /// <summary>The items of every page of a list call (<c>data</c> or <c>value</c>), as the service returned them.</summary>
    public static async IAsyncEnumerable<JsonObject> ItemsAsync(AsyncCollectionResult collection, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(collection);
        await foreach (var page in collection.GetRawPagesAsync().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            var json = JsonNode.Parse(page.GetRawResponse().Content.ToMemory().Span);
            if ((json?["data"] ?? json?["value"]) is JsonArray items)
            {
                foreach (var item in items.OfType<JsonObject>())
                {
                    yield return item;
                }
            }
        }
    }

    /// <summary>Every item of a list call, in service order.</summary>
    public static async Task<List<JsonObject>> ListAsync(AsyncCollectionResult collection, CancellationToken cancellationToken)
    {
        var items = new List<JsonObject>();
        await foreach (var item in ItemsAsync(collection, cancellationToken).ConfigureAwait(false))
        {
            items.Add(item);
        }

        return items;
    }

    /// <summary>JSON request content for a protocol call.</summary>
    public static BinaryContent Content(JsonNode json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return BinaryContent.Create(BinaryData.FromString(json.ToJsonString()));
    }

    /// <summary>A string value, or null when the node is missing, JSON null, or not a string.</summary>
    public static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

    private static string? NonEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>Logs each request's method, path, query, and <c>Foundry-Features</c> and <c>Operation-Id</c> headers with the response status, to stderr.</summary>
/// <remarks>On when <c>CONTOSO_HTTP_LOG=1</c>. No other header is logged, and SAS signatures in query strings are redacted.</remarks>
public sealed class RequestLogPolicy : PipelinePolicy
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("CONTOSO_HTTP_LOG") == "1";
    private static string? lastFeatures;

    /// <inheritdoc/>
    public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        ProcessNext(message, pipeline, currentIndex);
        Log(message);
    }

    /// <inheritdoc/>
    public override async ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
    {
        ArgumentNullException.ThrowIfNull(message);
        await ProcessNextAsync(message, pipeline, currentIndex).ConfigureAwait(false);
        Log(message);
    }

    private static void Log(PipelineMessage message)
    {
        var uri = message.Request.Uri;
        if (!Enabled || uri is null)
        {
            return;
        }

        var query = string.Join('&', uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.StartsWith("sig=", StringComparison.OrdinalIgnoreCase) ? "sig=REDACTED" : pair));
        var features = message.Request.Headers.TryGetValue("Foundry-Features", out var value) ? value : null;
        var shownFeatures = features is not null && features == lastFeatures ? "(same as above)" : features ?? "-";
        lastFeatures = features ?? lastFeatures;
        var operation = message.Request.Headers.TryGetValue("Operation-Id", out var operationId) ? $" operation-id={operationId}" : "";
        var status = message.Response?.Status.ToString(CultureInfo.InvariantCulture) ?? "no response";
        ConsoleOutput.Info($"http: {message.Request.Method} {uri.AbsolutePath}{(query.Length > 0 ? "?" + query : "")} features={shownFeatures}{operation} -> {status}");
    }
}
