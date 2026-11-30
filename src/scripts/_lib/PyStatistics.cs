// Python number rules for the file-based apps in src/scripts: `#:include _lib/PyStatistics.cs` with the
// ContosoTravel.Agent.Tools `#:project` directive (for PythonJson.FormatFloat).
using System.Globalization;
using System.Numerics;
using ContosoTravel.Agent.Tools;

namespace ContosoTravel.Scripts;

/// <summary>
/// The Python number rules that the session's tables depend on: <c>statistics.mean</c>, the nearest-rank percentile
/// of the Python scripts, <c>round</c>, <c>str(float)</c>, and <c>format(value, ".Nf")</c>, so a port prints the
/// same digits.
/// </summary>
public static class PyStatistics
{
    // Every binary fraction a double (or a midpoint between two doubles) can have fits in 1075 decimal places.
    private const int FractionDigits = 1100;
    private static readonly BigInteger FractionScale = BigInteger.Pow(10, FractionDigits);

    /// <summary>
    /// <c>statistics.mean(values)</c>: the exact sum divided by the count, rounded once to the nearest double (ties to
    /// even). A plain <c>sum / count</c> can differ in the last bit (<c>[0.1, 0.2, 0.3]</c> gives 0.2 here and
    /// 0.20000000000000004 there).
    /// </summary>
    /// <exception cref="InvalidOperationException"><paramref name="values"/> is empty.</exception>
    public static double Mean(IReadOnlyCollection<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            throw new InvalidOperationException("mean requires at least one data point");
        }

        if (values.Any(value => !double.IsFinite(value)))
        {
            return values.Sum() / values.Count;
        }

        var sum = BigInteger.Zero;
        foreach (var value in values)
        {
            sum += Scaled(value);
        }

        return Divide(sum, new BigInteger(values.Count) << 1074);
    }

    /// <summary>
    /// The percentile the Python scripts used: the item at index <c>round(fraction * (n - 1))</c> (ties to even) of the
    /// sorted values, or null when there are none.
    /// </summary>
    public static double? Percentile(IReadOnlyCollection<double> values, double fraction)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return null;
        }

        var ordered = values.Order().ToList();
        return ordered[Math.Min(ordered.Count - 1, (int)Math.Round(fraction * (ordered.Count - 1), MidpointRounding.ToEven))];
    }

    /// <summary><c>format(value, ".Nf")</c>: the exact binary value rounded half to even, so 4.125 gives 4.12 and 2.5 gives 2.</summary>
    /// <remarks>.NET's fixed-point format rounds the exact value the same way; the tests pin the tie cases.</remarks>
    public static string Fixed(double value, int decimals) =>
        value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary><c>round(value, digits)</c> for a float: <see cref="Fixed"/> read back as the nearest double.</summary>
    public static double Round(double value, int digits) =>
        double.IsFinite(value) ? double.Parse(Fixed(value, digits), NumberStyles.Float, CultureInfo.InvariantCulture) : value;

    /// <summary><c>str(value)</c> for a float: the shortest text that reads back as the same double, such as <c>12.0</c> or <c>1e-05</c>.</summary>
    public static string Str(double value) => PythonJson.FormatFloat(value);

    // value * 2^1074, an integer for every finite double.
    private static BigInteger Scaled(double value)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xF_FFFF_FFFF_FFFFL;
        var scaled = exponent == 0 ? new BigInteger(mantissa) : new BigInteger(mantissa | (1L << 52)) << (exponent - 1);
        return bits < 0 ? -scaled : scaled;
    }

    // numerator / denominator rounded once: exact decimal digits, plus a trailing 1 when a remainder is left, so
    // double.Parse (exact since .NET Core 3.0) rounds to the right side of every midpoint.
    private static double Divide(BigInteger numerator, BigInteger denominator)
    {
        var whole = BigInteger.DivRem(BigInteger.Abs(numerator), denominator, out var remainder);
        var fraction = BigInteger.DivRem(remainder * FractionScale, denominator, out var rest);
        var text = string.Concat(
            whole.ToString(CultureInfo.InvariantCulture),
            ".",
            fraction.ToString(CultureInfo.InvariantCulture).PadLeft(FractionDigits, '0'),
            rest.IsZero ? "" : "1");
        var result = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        return numerator.Sign < 0 ? -result : result;
    }
}
