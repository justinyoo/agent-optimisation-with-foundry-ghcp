using System.ClientModel;
using System.Text.Json;
using Azure;
using Azure.Identity;

namespace ContosoTravel.Web.Services;

/// <summary>One-line descriptions of the errors the page shows; the log keeps the full exception.</summary>
public static class ErrorText
{
    private const int MaxLength = 240;

    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var text = exception switch
        {
            ClientResultException { Status: > 0 } failed => $"HTTP {failed.Status}{ServiceError(failed.GetRawResponse()?.Content)}",
            RequestFailedException { Status: > 0 } failed => $"HTTP {failed.Status}{(string.IsNullOrEmpty(failed.ErrorCode) ? "" : $" {failed.ErrorCode}")}",
            AuthenticationFailedException or CredentialUnavailableException =>
                "Azure sign-in failed. Running locally? Sign in with az login and set AZURE_TOKEN_CREDENTIALS=AzureCliCredential.",
            TaskCanceledException or TimeoutException => "The request timed out.",
            HttpRequestException network => $"Network error: {FirstLine(network.Message)}",
            _ => FirstLine(exception.Message),
        };
        return text.Length <= MaxLength ? text : string.Concat(text.AsSpan(0, MaxLength - 1), "…");
    }

    // Foundry and the OpenAI-compatible endpoints answer {"error": {"code": "...", "message": "..."}}.
    private static string ServiceError(BinaryData? content)
    {
        if (content is null || content.ToMemory().IsEmpty)
        {
            return "";
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            if (!document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return "";
            }

            var code = error.TryGetProperty("code", out var codeValue) && codeValue.ValueKind == JsonValueKind.String ? codeValue.GetString() : null;
            var message = error.TryGetProperty("message", out var messageValue) && messageValue.ValueKind == JsonValueKind.String ? messageValue.GetString() : null;
            return (code, message) switch
            {
                ({ Length: > 0 }, { Length: > 0 }) => $" {code}: {FirstLine(message)}",
                ({ Length: > 0 }, _) => $" {code}",
                (_, { Length: > 0 }) => $": {FirstLine(message)}",
                _ => "",
            };
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static string FirstLine(string text)
    {
        var line = text.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        return (end < 0 ? line : line[..end]).ToString();
    }
}
