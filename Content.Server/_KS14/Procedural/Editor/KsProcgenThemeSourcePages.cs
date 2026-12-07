namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Literal source pages, preserving UTF-16 surrogate and CRLF boundaries.</summary>
internal static class KsProcgenThemeSourcePages
{
    internal const int MaximumPageCharacters = 4096;

    internal static string[] Capture(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [string.Empty];
        var pages = new List<string>();
        for (var start = 0; start < text.Length;)
        {
            var end = Math.Min(start + MaximumPageCharacters, text.Length);
            if (end < text.Length && (char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]) ||
                text[end - 1] == '\r' && text[end] == '\n')) end--;
            pages.Add(text[start..end]);
            start = end;
        }
        return pages.ToArray();
    }
}
