using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Binds the scalar tool arguments with pydantic's lax-mode coercions, which the Python agent applies before a tool runs.
/// </summary>
/// <remarks>
/// Models occasionally send <c>"3"</c> or <c>3.0</c> for an integer or <c>"true"</c> for a boolean. Pydantic 2 accepts
/// those, so the .NET tools do too: integers take integral floats, booleans, and integer strings (underscores and a
/// <c>.0</c> fraction allowed); booleans take 0/1 and the strings <c>true/false, t/f, yes/no, y/n, on/off, 1/0</c> in
/// any ASCII case; floats take booleans and numeric strings, including <c>inf</c> and <c>nan</c>. Anything else is
/// rejected, as pydantic rejects it. Strings, lists, and objects keep the default (exact) binding, matching pydantic,
/// which converts none of them. One difference remains: Python ints are unbounded, while the integer parameters are
/// 64-bit (pydantic itself caps integral floats at that range).
/// </remarks>
internal static partial class LaxArguments
{
    private static readonly HashSet<string> TrueStrings = ["1", "on", "t", "true", "y", "yes"];
    private static readonly HashSet<string> FalseStrings = ["0", "off", "f", "false", "n", "no"];
    private static readonly double Int64Limit = Math.Pow(2, 63);

    public static AIFunctionFactoryOptions.ParameterBindingOptions Configure(ParameterInfo parameter)
    {
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        return type == typeof(int) || type == typeof(long) || type == typeof(bool) || type == typeof(double)
            ? new AIFunctionFactoryOptions.ParameterBindingOptions { BindParameter = Bind }
            : default;
    }

    private static object? Bind(ParameterInfo parameter, AIFunctionArguments arguments)
    {
        if (!arguments.TryGetValue(parameter.Name!, out var value))
        {
            return parameter.HasDefaultValue
                ? parameter.DefaultValue
                : throw new ArgumentException($"The arguments dictionary is missing a value for the required parameter '{parameter.Name}'.", nameof(arguments));
        }

        var element = value switch
        {
            null => default,
            JsonElement json => json,
            _ => JsonSerializer.SerializeToElement(value, ToolJson.Options.GetTypeInfo(value.GetType())),
        };
        var underlying = Nullable.GetUnderlyingType(parameter.ParameterType);
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return underlying is not null ? null : throw Invalid(parameter);
        }

        var type = underlying ?? parameter.ParameterType;
        return (type == typeof(bool) ? ToBool(element) : type == typeof(double) ? ToFloat(element) : ToInteger(element, type))
            ?? throw Invalid(parameter);
    }

    private static object? ToInteger(JsonElement element, Type type)
    {
        BigInteger? integer = element.ValueKind switch
        {
            JsonValueKind.True => 1,
            JsonValueKind.False => 0,
            JsonValueKind.Number => IntegralNumber(PyNumber.From(element)),
            JsonValueKind.String => IntegerString().Match(element.GetString()!.Trim()) is { Success: true } match
                ? BigInteger.Parse(match.Groups["digits"].Value.Replace("_", "", StringComparison.Ordinal), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)
                : null,
            _ => null,
        };
        if (integer is not { } value)
        {
            return null;
        }

        if (type == typeof(long))
        {
            return value >= long.MinValue && value <= long.MaxValue ? (long)value : null;
        }

        return value >= int.MinValue && value <= int.MaxValue ? (int)value : null;
    }

    // Pydantic takes an int as is and a float only when it is integral and inside the 64-bit range.
    private static BigInteger? IntegralNumber(PyNumber number)
    {
        if (number.IsInt)
        {
            return BigInteger.Parse(number.ToString(), CultureInfo.InvariantCulture);
        }

        var real = number.ToDouble();
        return double.IsFinite(real) && Math.Floor(real) == real && Math.Abs(real) < Int64Limit ? new BigInteger(real) : null;
    }

    private static object? ToBool(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.False:
                return false;
            case JsonValueKind.Number:
                var number = PyNumber.From(element);
                var real = number.ToDouble();
                return number.IsInt
                    ? (number.ToString() switch { "0" => false, "1" => true, _ => null })
                    : real == 0 ? false : real == 1 ? true : null;
            case JsonValueKind.String:
                var text = element.GetString()!;
                if (!Ascii.IsValid(text))
                {
                    return null;
                }

                var lowered = text.ToLowerInvariant();
                return TrueStrings.Contains(lowered) ? true : FalseStrings.Contains(lowered) ? false : null;
            default:
                return null;
        }
    }

    private static object? ToFloat(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.True:
                return 1.0;
            case JsonValueKind.False:
                return 0.0;
            case JsonValueKind.Number:
                return PyNumber.From(element).ToDouble();
            case JsonValueKind.String:
                var text = element.GetString()!.Trim();
                if (SpecialFloatString().Match(text) is { Success: true } special)
                {
                    return special.Groups["name"].Value.Equals("nan", StringComparison.OrdinalIgnoreCase)
                        ? double.NaN
                        : special.Groups["sign"].Value == "-" ? double.NegativeInfinity : double.PositiveInfinity;
                }

                return FloatString().IsMatch(text)
                    ? double.Parse(text.Replace("_", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture)
                    : null;
            default:
                return null;
        }
    }

    private static ArgumentException Invalid(ParameterInfo parameter) => new(
        $"The value for '{parameter.Name}' is not a valid {(Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType).Name}.",
        parameter.Name);

    [GeneratedRegex(@"^(?<digits>[+-]?[0-9](?:_?[0-9])*)(?:\.0+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerString();

    [GeneratedRegex(@"^(?<sign>[+-]?)(?<name>(?i:inf|infinity|nan))\z", RegexOptions.CultureInvariant)]
    private static partial Regex SpecialFloatString();

    [GeneratedRegex(@"^[+-]?(?:[0-9](?:_?[0-9])*(?:\.(?:[0-9](?:_?[0-9])*)?)?|\.[0-9](?:_?[0-9])*)(?:[eE][+-]?[0-9](?:_?[0-9])*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex FloatString();
}
