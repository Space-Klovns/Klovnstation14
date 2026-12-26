using System.Text.Json;

namespace Content.Server._KS14.Voice;

/// <summary>
///     Reads the text messages a microphone page may send. They come from anyone who can reach the status host, so
///         nothing in them may throw.
/// </summary>
internal static class KsVoicePageMessages
{
    public static bool IsPing(ReadOnlySpan<byte> message)
    {
        try
        {
            using var document = JsonDocument.Parse(message.ToArray());
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("type", out var typeElement) &&
                typeElement.ValueKind == JsonValueKind.String &&
                typeElement.GetString() == "ping")
            {
                return true;
            }
        }
        catch (Exception e) when (IsBadJson(e))
        {
        }

        return false;
    }

    public static bool TryParseAuth(ReadOnlySpan<byte> message, out string token)
    {
        token = string.Empty;

        try
        {
            using var document = JsonDocument.Parse(message.ToArray());
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out var typeElement) ||
                typeElement.ValueKind != JsonValueKind.String ||
                typeElement.GetString() != "auth" ||
                !root.TryGetProperty("token", out var tokenElement) ||
                tokenElement.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            token = tokenElement.GetString() ?? string.Empty;
            return token.Length > 0;
        }
        catch (Exception e) when (IsBadJson(e))
        {
            return false;
        }
    }

    /// <summary>
    ///     What reading a page's JSON throws when it is malformed: text that isn't JSON, or, only once a string is read,
    ///         one that isn't valid Unicode (an escaped lone surrogate).
    /// </summary>
    private static bool IsBadJson(Exception exception)
        => exception is JsonException or InvalidOperationException;
}
