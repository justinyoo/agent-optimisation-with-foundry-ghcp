using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

// Expected values are CPython 3.12's statistics.mean, format(), and round().
public sealed class PyStatisticsTests
{
    [Fact]
    public void Mean_rounds_the_exact_sum_once_like_statistics_mean()
    {
        Assert.Equal(0.2, PyStatistics.Mean([0.1, 0.2, 0.3]));
        Assert.Equal("8826.223333333333", PyStatistics.Str(PyStatistics.Mean([7866.18, 10612.5, 7999.99])));
        Assert.Equal(1.5, PyStatistics.Mean([1.0, 2.0]));
    }

    [Theory]
    [InlineData(4.125, 2, "4.12")]
    [InlineData(0.375, 2, "0.38")]
    [InlineData(2.675, 2, "2.67")]
    [InlineData(2.5, 0, "2")]
    [InlineData(3.5, 0, "4")]
    [InlineData(-0.001, 2, "-0.00")]
    public void Fixed_rounds_the_binary_value_half_to_even(double value, int decimals, string expected) =>
        Assert.Equal(expected, PyStatistics.Fixed(value, decimals));

    [Fact]
    public void Percentile_picks_the_item_at_the_rounded_index()
    {
        double[] values = [3, 1, 2, 4];

        Assert.Equal(3.0, PyStatistics.Percentile(values, 0.5));
        Assert.Equal(4.0, PyStatistics.Percentile(values, 0.95));
        Assert.Null(PyStatistics.Percentile([], 0.5));
    }
}
