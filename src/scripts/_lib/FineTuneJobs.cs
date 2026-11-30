// Fine-tuning job output for the file-based apps in src/scripts: `#:include _lib/FineTuneJobs.cs`.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ContosoTravel.Scripts;

/// <summary>
/// Reads the JSON that <c>azd ai finetuning jobs show|list --output json</c> prints, the way
/// <c>scripts/09-fine-tune.sh</c> read it with <c>sed</c> and <c>jq</c>.
/// </summary>
public static class FineTuneJobs
{
    /// <summary>
    /// The JSON document in command output that may start with progress lines: everything from the first line that
    /// starts with <c>{</c> or <c>[</c> (like <c>sed -n '/^[[:space:]]*{/,$p'</c>), or null when there is none.
    /// </summary>
    public static JsonNode? ParseOutput(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var lines = output.ReplaceLineEndings("\n").Split('\n');
        for (var start = 0; start < lines.Length; start++)
        {
            if (lines[start].TrimStart() is ['{' or '[', ..])
            {
                try
                {
                    return JsonNode.Parse(string.Join('\n', lines[start..]));
                }
                catch (JsonException)
                {
                    // A log line that starts with a bracket; keep looking.
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The first <c>status</c> in the document, lowercased: jq's <c>.. | objects | .status? // empty</c> then
    /// <c>head -1</c>, so objects are visited in document order and null or false values are skipped.
    /// </summary>
    public static string? Status(JsonNode? document) =>
        Objects(document).Select(item => Text(item["status"])).FirstOrDefault(status => status is not null)?.ToLowerInvariant();

    /// <summary>
    /// The ID of the first job whose <c>suffix</c> is <paramref name="suffix"/>: jq's
    /// <c>.. | objects | select(.suffix == $suffix) | (.id // .jobId // .job_id)</c> then <c>head -1</c>.
    /// </summary>
    public static string? JobId(JsonNode? document, string suffix) =>
        Objects(document)
            .Where(item => item["suffix"] is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() == suffix)
            .Select(item => Text(item["id"]) ?? Text(item["jobId"]) ?? Text(item["job_id"]))
            .FirstOrDefault(id => id is not null);

    // jq's `.. | objects`: every object, the node itself first, then its children in document order.
    private static IEnumerable<JsonObject> Objects(JsonNode? node)
    {
        if (node is JsonObject item)
        {
            yield return item;
        }

        IEnumerable<JsonNode?> children = node switch
        {
            JsonObject mapping => mapping.Select(pair => pair.Value),
            JsonArray list => list,
            _ => [],
        };
        foreach (var child in children)
        {
            foreach (var descendant in Objects(child))
            {
                yield return descendant;
            }
        }
    }

    // jq -r's text of a value; null and false count as missing, as with `//`.
    private static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value when value.GetValueKind() is JsonValueKind.False or JsonValueKind.Null => null,
        _ => node.ToJsonString(),
    };
}
