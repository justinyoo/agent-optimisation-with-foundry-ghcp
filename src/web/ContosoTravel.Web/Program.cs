using Azure.Core;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using ContosoTravel.Shared;
using ContosoTravel.Web.Components;
using ContosoTravel.Web.Core;
using ContosoTravel.Web.Services;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.FluentUI.AspNetCore.Components;

var builder = WebApplication.CreateBuilder(args);

// No AZURE_CLIENT_ID: in Container Apps this is the app's system-assigned identity (the app's settings pin
// AZURE_TOKEN_CREDENTIALS=ManagedIdentityCredential). Locally, set AZURE_TOKEN_CREDENTIALS=AzureCliCredential.
var credential = new DefaultAzureCredential();
builder.Services.AddSingleton<TokenCredential>(credential);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddFluentUIComponents();
builder.Services.AddHealthChecks();

builder.Services.AddSingleton<PortalSettings>();
builder.Services.AddSingleton(services => PortalPrompts.Load(services.GetRequiredService<PortalSettings>().PromptsFile));
builder.Services.AddSingleton<FoundryProject>();
builder.Services.AddSingleton<IAgentCatalog, FoundryAgentCatalog>();
builder.Services.AddSingleton(services => new AgentRuntimeService(
    services.GetRequiredService<IAgentCatalog>(),
    services.GetRequiredService<PortalSettings>().RuntimeDefaults,
    TimeProvider.System));
builder.Services.AddSingleton<ConciergeService>();

if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    // Entra ID ingestion with the same identity: needs Monitoring Metrics Publisher on the component.
    builder.Services.AddOpenTelemetry().UseAzureMonitor(options => options.Credential = credential);
}

var app = builder.Build();

var settings = app.Services.GetRequiredService<PortalSettings>();
var prompts = app.Services.GetRequiredService<PortalPrompts>();
app.Logger.LogInformation(
    "Portal files: fixtures {FixturesDirectory} ({FixtureCount} files), receipts {ReceiptsDirectory}, prompts {PromptsFile} ({PromptCount} prompts)",
    settings.FixturesDirectory,
    Directory.Exists(settings.FixturesDirectory) ? Directory.GetFiles(settings.FixturesDirectory, "*", SearchOption.AllDirectories).Length : 0,
    settings.ReceiptsDirectory,
    settings.PromptsFile,
    prompts.Prompts.Count);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// Receipt images: /receipts/{id}.png from CONTOSO_FIXTURES_DIR/receipts. Only PNG files; the receipt JSON stays private.
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(settings.ReceiptsDirectory),
    RequestPath = "/receipts",
    ContentTypeProvider = new FileExtensionContentTypeProvider(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [".png"] = "image/png" }),
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = "public, max-age=3600",
});

app.MapStaticAssets();

// For probes: answers without calling Foundry.
app.MapHealthChecks("/healthz");

// Unknown API routes, including the Python portal's JSON /api/chat that only its old script used: a JSON 404 for every
// method. With no body, the status code pages would re-run the request against the not-found page (POST: 400).
app.MapFallback("/api/{**path}", () => Results.Json(new { detail = "Not Found" }, statusCode: StatusCodes.Status404NotFound));

// The Python portal's schema and status codes; the deployment check (src/scripts/check-deployment.cs) reads it.
// Always a fresh lookup, like Python, so it reports a version switch at once.
app.MapGet("/api/health", async (AgentRuntimeService runtime, ILogger<Program> logger, CancellationToken cancellationToken) =>
{
    try
    {
        var details = await runtime.GetAsync(refresh: true, cancellationToken);
        return Results.Json(new
        {
            status = "ok",
            agent = details.Agent,
            state = details.State,
            active_version = details.ActiveVersion,
            latest_version = details.LatestVersion,
            version_status = details.VersionStatus,
            model = details.Model,
            configuration = details.Configuration,
            instruction_sha = details.InstructionSha,
        });
    }
    catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
    {
        logger.LogWarning(exception, "Hosted Agent health lookup failed");
        return Results.Json(new { status = "degraded", agent = runtime.AgentName, error = exception.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
