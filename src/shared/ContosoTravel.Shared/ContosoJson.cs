using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ContosoTravel.Shared;

/// <summary>
/// JSON settings shared by the apps, the scripts, and the tests.
/// </summary>
/// <remarks>
/// Property names are snake_case and non-ASCII text is written as-is, like Python's
/// <c>json.dumps(value, ensure_ascii=False)</c>. Dictionary keys and <c>JsonObject</c> keys keep their spelling.
/// The options set <see cref="JsonSerializerOptions.TypeInfoResolver"/> explicitly because file-based apps
/// (PublishAot=true by default) turn off reflection-based serialization unless a resolver is configured.
/// Pass them as <c>Options.GetTypeInfo(type)</c> to serialize without trimming warnings in those apps.
/// </remarks>
public static class ContosoJson
{
    /// <summary>Compact output: one value per line, suitable for stdout results and JSON Lines files.</summary>
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    /// <summary>Indented output with two spaces and <c>\n</c> line endings on every OS.</summary>
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = indented,
            NewLine = "\n",
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.MakeReadOnly();
        return options;
    }
}
