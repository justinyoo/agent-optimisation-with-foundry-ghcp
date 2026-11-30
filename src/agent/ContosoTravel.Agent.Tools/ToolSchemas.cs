using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ContosoTravel.Agent.Tools;

/// <summary>
/// Tool definitions in the plain format that fine-tuning accepts.
/// </summary>
/// <remarks>
/// Port of <c>agent_tool_schemas()</c>, <c>_plain_schema()</c>, and <c>_with_listed_properties()</c> in
/// <c>src/training/trace_dataset.py</c>. The fine-tuning validator rejects schema extras such as <c>title</c>,
/// <c>default</c>, and nullable unions, and Azure's working tool-calling samples give every object explicit
/// <c>properties</c> and <c>required</c>.
/// </remarks>
public static class ToolSchemas
{
    /// <summary>
    /// The fine-tuning <c>tools</c> entries, <c>{"type": "function", "function": {"name", "description", "parameters"}}</c>,
    /// for the given tools (normally <c>ContosoTools.Create(FixtureStore.Default)</c>, which reads no fixture to describe them).
    /// </summary>
    public static JsonArray ForFineTuning(IEnumerable<AIFunction> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var result = new JsonArray();
        foreach (var tool in tools)
        {
            var spec = new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = Py.ToNode(tool.JsonSchema),
                },
            };
            result.Append(WithListedProperties(Plain(spec)));
        }

        return result;
    }

    /// <summary>
    /// Removes what the fine-tuning validator rejects, at every level: <c>title</c> and <c>default</c> keys,
    /// <c>additionalProperties: true</c>, and nullable unions. A union with one non-null option becomes that option,
    /// whether it is written as <c>anyOf</c> (pydantic) or as a <c>type</c> array (Microsoft.Extensions.AI).
    /// </summary>
    public static JsonNode? Plain(JsonNode? schema)
    {
        switch (schema)
        {
            case JsonArray array:
                return new JsonArray([.. array.Select(Plain)]);
            case JsonObject obj:
                var properties = obj.ToList();
                if (obj["anyOf"] is JsonArray { Count: > 0 } options
                    && options.Where(option => !IsNullSchema(option)).ToList() is [JsonObject concrete])
                {
                    properties.RemoveAll(property => property.Key == "anyOf");
                    foreach (var property in concrete)
                    {
                        var index = properties.FindIndex(existing => existing.Key == property.Key);
                        if (index >= 0)
                        {
                            properties[index] = property;
                        }
                        else
                        {
                            properties.Add(property);
                        }
                    }
                }

                var plain = new JsonObject();
                foreach (var (key, value) in properties)
                {
                    if (key is "title" or "default" || (key == "additionalProperties" && value?.GetValueKind() == JsonValueKind.True))
                    {
                        continue;
                    }

                    plain[key] = key == "type" && value is JsonArray types ? PlainType(types) : Plain(value);
                }

                return plain;
            default:
                return schema?.DeepClone();
        }
    }

    /// <summary>Gives every object schema <c>properties</c> and <c>required</c>, empty when missing.</summary>
    public static JsonNode? WithListedProperties(JsonNode? schema)
    {
        switch (schema)
        {
            case JsonArray array:
                return new JsonArray([.. array.Select(WithListedProperties)]);
            case JsonObject obj:
                var listed = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    listed[key] = WithListedProperties(value);
                }

                if (IsString(listed["type"], "object"))
                {
                    if (!listed.ContainsKey("properties"))
                    {
                        listed["properties"] = new JsonObject();
                    }

                    if (!listed.ContainsKey("required"))
                    {
                        listed["required"] = new JsonArray();
                    }
                }

                return listed;
            default:
                return schema?.DeepClone();
        }
    }

    private static JsonNode? PlainType(JsonArray types)
    {
        var nonNull = types.Where(type => !IsString(type, "null")).ToList();
        return nonNull.Count == 1 && nonNull.Count < types.Count ? nonNull[0]?.DeepClone() : Plain(types);
    }

    private static bool IsNullSchema(JsonNode? option) => option is JsonObject schema && IsString(schema["type"], "null");

    private static bool IsString(JsonNode? node, string expected) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.GetValue<string>() == expected;
}
