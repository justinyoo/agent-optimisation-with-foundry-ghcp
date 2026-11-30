using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class RetryPolicyTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(401, true)]
    [InlineData(403, true)]
    [InlineData(404, true)]
    [InlineData(409, true)]
    [InlineData(429, true)]
    [InlineData(500, true)]
    [InlineData(503, true)]
    [InlineData(599, true)]
    [InlineData(200, false)]
    [InlineData(400, false)]
    [InlineData(405, false)]
    [InlineData(412, false)]
    public void IsRetryable_RetriesWhatANewProjectAnswersWhileItSettles(int status, bool retryable) =>
        Assert.Equal(retryable, RetryPolicy.IsRetryable(status));

    [Fact]
    public void NextDelay_DoublesToTheCap_HonorsLongerRetryAfter_AndStopsAtTheDeadline()
    {
        var policy = RetryPolicy.Default;
        var plenty = TimeSpan.FromMinutes(10);

        Assert.Equal([5.0, 10, 20, 30, 30], Enumerable.Range(1, 5).Select(attempt => policy.NextDelay(attempt, null, plenty).TotalSeconds));
        Assert.Equal(45, policy.NextDelay(1, TimeSpan.FromSeconds(45), plenty).TotalSeconds);
        Assert.Equal(60, policy.NextDelay(1, TimeSpan.FromMinutes(10), plenty).TotalSeconds);
        Assert.Equal(10, policy.NextDelay(2, TimeSpan.FromSeconds(1), plenty).TotalSeconds);
        Assert.Equal(3, policy.NextDelay(4, TimeSpan.FromSeconds(45), TimeSpan.FromSeconds(3)).TotalSeconds);
        Assert.Equal(TimeSpan.Zero, policy.NextDelay(1, null, TimeSpan.FromSeconds(-1)));
    }
}
