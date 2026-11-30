// Retry rules for the file-based apps in src/scripts: `#:include _lib/RetryPolicy.cs`.
namespace ContosoTravel.Scripts;

/// <summary>
/// When and how long to wait before asking a just-provisioned Foundry project again: exponential backoff from
/// <see cref="InitialDelay"/> up to <see cref="MaximumDelay"/>, honoring <c>Retry-After</c>, never past the deadline.
/// </summary>
/// <param name="InitialDelay">The wait after the first failed attempt.</param>
/// <param name="MaximumDelay">The longest backoff wait.</param>
public sealed record RetryPolicy(TimeSpan InitialDelay, TimeSpan MaximumDelay)
{
    /// <summary>5 seconds, doubling to at most 30 seconds.</summary>
    public static RetryPolicy Default { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30));

    /// <summary>The longest <c>Retry-After</c> wait honored.</summary>
    public static TimeSpan MaximumRetryAfter { get; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// True for the answers a project gives while it is still settling after provisioning: no response yet
    /// (<paramref name="status"/> 0: DNS or connection failure), 401 and 403 (new role assignments still propagating),
    /// 404 (project not visible yet), 409 (conflicting operation), 429 (throttled), and every 5xx.
    /// </summary>
    public static bool IsRetryable(int status) => status is 0 or 401 or 403 or 404 or 409 or 429 or (>= 500 and <= 599);

    /// <summary>The wait after failed attempt number <paramref name="attempt"/> (1 for the first).</summary>
    /// <param name="attempt">The 1-based number of the attempt that just failed.</param>
    /// <param name="retryAfter">The service's <c>Retry-After</c> hint, if any; used when longer than the backoff.</param>
    /// <param name="remaining">Time left before the deadline; the wait never exceeds it.</param>
    public TimeSpan NextDelay(int attempt, TimeSpan? retryAfter, TimeSpan remaining)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        var delay = InitialDelay * Math.Pow(2, Math.Min(attempt - 1, 20));
        if (delay > MaximumDelay)
        {
            delay = MaximumDelay;
        }

        if (retryAfter is { } hint && hint > delay)
        {
            delay = hint < MaximumRetryAfter ? hint : MaximumRetryAfter;
        }

        if (delay > remaining)
        {
            delay = remaining;
        }

        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }
}
