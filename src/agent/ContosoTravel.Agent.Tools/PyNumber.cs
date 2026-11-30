using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// A JSON number with Python's int/float distinction, arithmetic, comparison, and formatting.
/// </summary>
/// <remarks>
/// The Python tools work on values from <c>json.load</c>, where a literal with a fraction or an
/// exponent is a float and anything else is an arbitrary-precision int. Keeping that distinction
/// lets sums stay ints (<c>285 + 22</c> is <c>307</c>, not <c>307.0</c>) and floats print the way
/// Python prints them.
/// </remarks>
internal readonly struct PyNumber
{
    private readonly BigInteger _integer;
    private readonly double _float;

    private PyNumber(BigInteger integer)
    {
        _integer = integer;
        IsInt = true;
    }

    private PyNumber(double value) => _float = value;

    public bool IsInt { get; }

    public bool IsZero => IsInt ? _integer.IsZero : _float == 0;

    public static PyNumber Int(BigInteger value) => new(value);

    public static PyNumber Float(double value) => new(value);

    /// <summary>Parses a JSON number literal the way <c>json.loads</c> does.</summary>
    public static PyNumber Parse(string literal) =>
        literal.AsSpan().IndexOfAny('.', 'e', 'E') >= 0
            ? Float(double.Parse(literal, NumberStyles.Float, CultureInfo.InvariantCulture))
            : Int(BigInteger.Parse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture));

    public static PyNumber From(JsonElement element) => element.ValueKind == JsonValueKind.Number
        ? Parse(element.GetRawText())
        : throw new InvalidOperationException($"Expected a JSON number but found {element.ValueKind}.");

    /// <summary>Python's <c>float(x)</c>: ints convert with correct rounding.</summary>
    public double ToDouble() => IsInt
        ? double.Parse(_integer.ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture)
        : _float;

    public static PyNumber operator +(PyNumber left, PyNumber right) =>
        left.IsInt && right.IsInt ? Int(left._integer + right._integer) : Float(left.ToDouble() + right.ToDouble());

    public static bool operator >(PyNumber left, PyNumber right) => Compare(left, right) > 0;

    public static bool operator <(PyNumber left, PyNumber right) => Compare(left, right) < 0;

    public static bool operator >=(PyNumber left, PyNumber right) => Compare(left, right) >= 0;

    public static bool operator <=(PyNumber left, PyNumber right) => Compare(left, right) <= 0;

    /// <summary>Python's <c>str()</c>.</summary>
    public override string ToString() => IsInt ? _integer.ToString(CultureInfo.InvariantCulture) : Repr(_float);

    /// <summary>A JSON node whose text is the Python literal, so ints stay ints and floats keep their <c>.0</c>.</summary>
    public JsonNode ToNode() => IsInt || double.IsFinite(_float) ? JsonNode.Parse(ToString())! : JsonValue.Create(_float);

    /// <summary>Python's <c>repr(float)</c>: shortest round-trip digits, <c>.0</c> on integral values, exponent outside 1e-4..1e16.</summary>
    public static string Repr(double value)
    {
        if (double.IsNaN(value))
        {
            return "nan";
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? "inf" : "-inf";
        }

        // .NET's "R" gives the same shortest round-trip digits as CPython; only the layout differs.
        var shortest = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
        var exponentAt = shortest.IndexOf('E', StringComparison.Ordinal);
        var mantissa = exponentAt < 0 ? shortest : shortest[..exponentAt];
        var exponent = exponentAt < 0 ? 0 : int.Parse(shortest[(exponentAt + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var dot = mantissa.IndexOf('.', StringComparison.Ordinal);
        var digits = dot < 0 ? mantissa : mantissa.Remove(dot, 1);
        var pointPosition = (dot < 0 ? mantissa.Length : dot) + exponent;

        var leadingZeros = 0;
        while (leadingZeros < digits.Length - 1 && digits[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        digits = digits[leadingZeros..].TrimEnd('0');
        pointPosition -= leadingZeros;
        if (digits.Length == 0)
        {
            digits = "0";
            pointPosition = 1;
        }

        string body;
        if (pointPosition is > -4 and <= 16)
        {
            body = pointPosition <= 0
                ? "0." + new string('0', -pointPosition) + digits
                : pointPosition >= digits.Length
                    ? digits + new string('0', pointPosition - digits.Length) + ".0"
                    : digits[..pointPosition] + "." + digits[pointPosition..];
        }
        else
        {
            var scientific = pointPosition - 1;
            body = (digits.Length == 1 ? digits : digits[..1] + "." + digits[1..])
                + (scientific < 0 ? "e-" : "e+")
                + Math.Abs(scientific).ToString("00", CultureInfo.InvariantCulture);
        }

        return double.IsNegative(value) ? "-" + body : body;
    }

    /// <summary>Python's <c>format(value, ".Nf")</c>: the exact binary value rounded half to even.</summary>
    public static string FormatFixed(double value, int decimals)
    {
        if (!double.IsFinite(value))
        {
            return Repr(value);
        }

        var digits = ScaledHalfEven(value, decimals, out var negative)
            .ToString(CultureInfo.InvariantCulture)
            .PadLeft(decimals + 1, '0');
        var text = decimals == 0 ? digits : digits[..^decimals] + "." + digits[^decimals..];
        return negative ? "-" + text : text;
    }

    /// <summary>Python's <c>round(value, ndigits)</c> for a float.</summary>
    public static double Round(double value, int ndigits)
    {
        if (!double.IsFinite(value))
        {
            return value;
        }

        var scaled = ScaledHalfEven(value, ndigits, out var negative);
        var rounded = double.Parse(
            scaled.ToString(CultureInfo.InvariantCulture) + "E-" + ndigits.ToString(CultureInfo.InvariantCulture),
            NumberStyles.Float,
            CultureInfo.InvariantCulture);
        return negative ? -rounded : rounded;
    }

    private static int? Compare(PyNumber left, PyNumber right)
    {
        if (left.IsInt && right.IsInt)
        {
            return left._integer.CompareTo(right._integer);
        }

        if (!left.IsInt && !right.IsInt)
        {
            return double.IsNaN(left._float) || double.IsNaN(right._float) ? null : left._float.CompareTo(right._float);
        }

        return left.IsInt ? CompareExactly(left._integer, right._float) : -CompareExactly(right._integer, left._float);
    }

    // Python compares ints and floats exactly instead of converting the int to a float first.
    private static int? CompareExactly(BigInteger integer, double value)
    {
        if (double.IsNaN(value))
        {
            return null;
        }

        if (double.IsInfinity(value))
        {
            return value > 0 ? -1 : 1;
        }

        var floor = Math.Floor(value);
        var comparison = integer.CompareTo(new BigInteger(floor));
        return comparison != 0 ? comparison : value > floor ? -1 : 0;
    }

    // value * 10^decimals rounded half to even on the exact binary value, as CPython's dtoa mode 3 does.
    private static BigInteger ScaledHalfEven(double value, int decimals, out bool negative)
    {
        var bits = BitConverter.DoubleToInt64Bits(value);
        negative = bits < 0;
        var exponentBits = (int)((bits >> 52) & 0x7FF);
        var fraction = bits & 0xF_FFFF_FFFF_FFFFL;
        BigInteger mantissa = exponentBits == 0 ? fraction : fraction | (1L << 52);
        var exponent = exponentBits == 0 ? -1074 : exponentBits - 1075;
        var scaled = mantissa * BigInteger.Pow(10, decimals);
        if (exponent >= 0)
        {
            return scaled << exponent;
        }

        var denominator = BigInteger.One << -exponent;
        var quotient = BigInteger.DivRem(scaled, denominator, out var remainder);
        var half = (remainder * 2).CompareTo(denominator);
        return half > 0 || (half == 0 && !quotient.IsEven) ? quotient + 1 : quotient;
    }
}
