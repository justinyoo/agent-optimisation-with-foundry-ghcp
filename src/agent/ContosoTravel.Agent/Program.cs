using Azure.AI.AgentServer.Core;
using Azure.AI.Projects;
using Azure.Identity;
using ContosoTravel.Agent.Tools;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Foundry.Hosting;
using Microsoft.Extensions.AI;
using OpenAI.Responses;

// Hosted, this is the platform identity. Locally, AZURE_TOKEN_CREDENTIALS can pin one credential, for example
// AzureCliCredential when a developer credential of another tenant would be picked first.
var credential = new DefaultAzureCredential();
var settings = await AgentSettings.LoadAsync(credential);

AIAgent agent = new AIProjectClient(new Uri(settings.ProjectEndpoint), credential).AsAIAgent(new ChatClientAgentOptions
{
    Name = "contoso-travel",
    Description = "Deterministic policy-aware travel concierge for employees of the fictional company Contoso.",
    // Tool errors reach the model as with the Python agent's defaults: "Error: Function failed." without exception
    // details (IncludeDetailedErrors stays false; Python words argument errors "Error: Argument parsing failed."),
    // at most 40 model round trips and 3 consecutive tool errors per request, and the calls of one model response
    // run concurrently (the tools are stateless).
    AllowConcurrentInvocation = true,
    ChatOptions = new ChatOptions
    {
        ModelId = settings.Model,
        Instructions = settings.Instructions,
        Tools = [.. ContosoTools.Create(FixtureStore.Default, settings.Toolset)],
        // Python: default_options={"store": False}. Foundry hosting also turns storage off for every turn, and its
        // readiness check fails while an agent would keep it on.
        RawRepresentationFactory = static _ => new CreateResponseOptions { StoredOutputEnabled = false },
    },
});

var builder = AgentHost.CreateBuilder(args);
// Requests from the portal and azd omit "model", so without a default response.model would be empty.
builder.WebApplicationBuilder.Configuration["ResponsesServer:DefaultModel"] = settings.Model;
// The response handler then looks the model name up as an agent name first and warns twice per request before it
// falls back to this agent, the only one registered. Its errors still show.
builder.WebApplicationBuilder.Logging.AddFilter(typeof(AgentFrameworkResponseHandler).FullName, LogLevel.Error);
builder.WebApplicationBuilder.AddFoundryResponses(agent);
builder.RegisterProtocol("responses", endpoints => endpoints.MapFoundryResponses());

var host = builder.Build();
host.App.Logger.LogInformation(
    "Starting agent version={Version} model={Model} config_source={ConfigSource} instruction_sha={InstructionSha} toolset={Toolset}",
    settings.Version,
    settings.Model,
    settings.Configuration.Source,
    settings.InstructionSha[..12],
    (int)settings.Toolset);
host.Run();
