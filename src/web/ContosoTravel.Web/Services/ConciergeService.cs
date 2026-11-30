using System.Diagnostics;
using System.Text.Json;
using ContosoTravel.Shared;
using ContosoTravel.Web.Core;
using OpenAI.Responses;

namespace ContosoTravel.Web.Services;

/// <summary>One reviewed travel request: the evidence summary, the call latency and the agent version that answered.</summary>
/// <param name="Summary">What the response shows.</param>
/// <param name="LatencyMs">How long the agent call took.</param>
/// <param name="Runtime">The agent runtime, or why it could not be read; a failed lookup does not fail the review.</param>
public sealed record ConciergeReview(EvidenceSummary Summary, long LatencyMs, RuntimeLookup Runtime);

/// <summary>
/// Port of <c>/api/chat</c> in <c>src/web/main.py</c>: compose the message with the attachment IDs, call the hosted
/// agent through its endpoint with <c>store=false</c>, and summarize the raw response with <see cref="EvidenceSummarizer"/>.
/// </summary>
public sealed class ConciergeService(FoundryProject project, PortalPrompts prompts, AgentRuntimeService runtime, ILogger<ConciergeService> logger)
{
    /// <exception cref="ArgumentException"><paramref name="message"/> is empty or blank.</exception>
    public async Task<ConciergeReview> ReviewAsync(string message, IEnumerable<string> attachments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var request = message.Trim();
        if (request.Length == 0)
        {
            throw new ArgumentException("message is required", nameof(message));
        }

        var stopwatch = Stopwatch.StartNew();
        var options = new CreateResponseOptions { StoredOutputEnabled = false };
        options.InputItems.Add(ResponseItem.CreateUserMessageItem(prompts.Compose(request, attachments)));

        var result = await project.AgentResponses.CreateResponseAsync(options, cancellationToken).ConfigureAwait(false);
        using var payload = JsonDocument.Parse(result.GetRawResponse().Content);
        var summary = EvidenceSummarizer.Summarize(payload.RootElement);
        var latencyMs = stopwatch.ElapsedMilliseconds;
        logger.LogInformation(
            "Hosted agent answered {ResponseId} in {LatencyMs} ms: outcome {Outcome}, tools [{Tools}], rules [{Rules}]",
            summary.ResponseId,
            latencyMs,
            summary.Outcome.Code,
            string.Join(", ", summary.ToolTimeline.Select(step => step.Tool)),
            string.Join(", ", summary.Policy.CitedRuleIds));

        var lookup = await runtime.TryGetAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (lookup.Error is { } error)
        {
            logger.LogWarning(error, "Hosted Agent runtime lookup failed after response {ResponseId}", summary.ResponseId);
        }

        return new ConciergeReview(summary, latencyMs, lookup);
    }
}
