using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// System.Text.Json settings local to the tools library.
/// </summary>
/// <remarks>
/// Property names are snake_case, matching the Python tools' JSON keys. Type metadata is source-generated, so the
/// options also work in file-based apps, which turn reflection-based serialization off. They bind the model's tool
/// arguments and serialize <see cref="PolicyDecision"/>; tool results are written by <see cref="PythonJson"/>
/// instead, so the encoder here (the safe default) never shapes text the model sees.
/// </remarks>
internal static class ToolJson
{
    public static JsonSerializerOptions Options => ToolJsonContext.Default.Options;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(PolicyDecision))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(long?))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement?))]
internal sealed partial class ToolJsonContext : JsonSerializerContext;
