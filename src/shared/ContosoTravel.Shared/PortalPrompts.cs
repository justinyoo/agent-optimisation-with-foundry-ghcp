using System.Text.Json;

namespace ContosoTravel.Shared;

/// <summary>A sample prompt the Travel Concierge Portal offers.</summary>
/// <param name="Id">The exploring question it must match, such as <c>HERO-01</c>.</param>
/// <param name="Label">The button text.</param>
/// <param name="Message">The request text, without attachments.</param>
/// <param name="Attachments">Receipt fixture IDs attached to the request, such as <c>REC-001</c>.</param>
public sealed record PortalPrompt(string Id, string Label, string Message, IReadOnlyList<string> Attachments);

/// <summary>
/// The portal's sample prompts from <c>data/portal-prompts.json</c>. The portal shows them, and the question-set
/// validator checks that each composed message equals the exploring question with the same ID.
/// </summary>
/// <param name="Description">What the file is for.</param>
/// <param name="AttachmentPrefix">The text between a message and its comma-separated attachment IDs.</param>
/// <param name="Prompts">The sample prompts in display order.</param>
public sealed record PortalPrompts(string Description, string AttachmentPrefix, IReadOnlyList<PortalPrompt> Prompts)
{
    /// <summary>Reads a portal prompts file.</summary>
    /// <exception cref="InvalidDataException">The file is not valid JSON or lacks a required field; the message names the file.</exception>
    public static PortalPrompts Load(string path)
    {
        var root = PythonValues.ReadFile(path);
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{path} must hold a JSON object.");
        }

        if (PythonValues.Get(root, "prompts") is not { ValueKind: JsonValueKind.Array } prompts)
        {
            throw new InvalidDataException($"{path} needs a prompts array.");
        }

        return new PortalPrompts(
            PythonValues.String(PythonValues.Get(root, "description")) ?? "",
            RequiredString(root, "attachment_prefix", path),
            [.. prompts.EnumerateArray().Select((prompt, index) => ReadPrompt(prompt, $"{path} prompts[{index}]"))]);
    }

    /// <summary>
    /// The message the portal sends: <paramref name="message"/>, then <see cref="AttachmentPrefix"/> and the
    /// attachment IDs joined with <c>", "</c> when there are any.
    /// </summary>
    public string Compose(string message, IEnumerable<string>? attachments)
    {
        ArgumentNullException.ThrowIfNull(message);
        var ids = attachments?.ToArray() ?? [];
        return ids.Length == 0 ? message : message + AttachmentPrefix + string.Join(", ", ids);
    }

    /// <summary>The message the portal sends for a sample prompt.</summary>
    public string Compose(PortalPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        return Compose(prompt.Message, prompt.Attachments);
    }

    private static PortalPrompt ReadPrompt(JsonElement prompt, string where)
    {
        if (prompt.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{where} must be a JSON object.");
        }

        if (PythonValues.Get(prompt, "attachments") is not { ValueKind: JsonValueKind.Array } attachments
            || attachments.EnumerateArray().Any(id => id.ValueKind != JsonValueKind.String))
        {
            throw new InvalidDataException($"{where} needs an attachments array of strings.");
        }

        return new PortalPrompt(
            RequiredString(prompt, "id", where),
            RequiredString(prompt, "label", where),
            RequiredString(prompt, "message", where),
            [.. attachments.EnumerateArray().Select(id => PythonValues.String(id)!)]);
    }

    private static string RequiredString(JsonElement value, string name, string where) =>
        PythonValues.String(PythonValues.Get(value, name)) ?? throw new InvalidDataException($"{where} needs a string {name}.");
}
