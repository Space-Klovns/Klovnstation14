using System.IO;

namespace Content.Shared._KS14.Localization;

/// <summary>
///     Indexes which values and attributes a Fluent resource defines in its own culture, without formatting anything.
/// </summary>
/// <remarks>
///     <para>
///         Fluent's bundle falls back to other cultures and resolves <c>{ references }</c>, so asking it whether a key
///             "exists" can't tell a translation from a borrowed one. The prototype resolver needs exactly that
///             distinction (a culture with no <c>ent-X</c> must inherit its parent's translation, not take a
///             fallback), so it asks this index first and only formats keys the index says are defined.
///     </para>
///     <para>
///         This is a line scanner, not a Fluent parser: it recognises a message by an unindented
///             <c>identifier =</c>, its value by text after the <c>=</c> or on an indented continuation line before any
///             attribute, and an attribute by an indented <c>.identifier =</c>. Terms (<c>-term</c>), comments and
///             junk are ignored. A later definition of the same id replaces an earlier one, as overriding resources do.
///             Both the packaging compiler and the runtime fallback use it, so they classify keys identically.
///     </para>
/// </remarks>
public sealed class KsFluentMessageIndex
{
    private readonly Dictionary<string, HashSet<string>> _messages = new(StringComparer.Ordinal);

    /// <summary>Adds one resource file's messages. Later files override earlier ones message by message.</summary>
    public void AddResource(string source)
    {
        using var reader = new StringReader(source);
        HashSet<string>? patterns = null;
        var inAttribute = false;
        while (reader.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            if (!char.IsWhiteSpace(line[0]))
            {
                patterns = null;
                inAttribute = false;
                var equals = line.IndexOf('=');
                if (equals < 1)
                    continue;
                var id = line[..equals].TrimEnd();
                if (!IsIdentifier(id))
                    continue;
                patterns = new HashSet<string>(StringComparer.Ordinal);
                _messages[id] = patterns;
                if (!string.IsNullOrWhiteSpace(line[(equals + 1)..]))
                    patterns.Add("");
                continue;
            }
            if (patterns == null)
                continue;
            var content = line.TrimStart();
            var attributeEquals = content.IndexOf('=');
            if (content.StartsWith('.') && attributeEquals > 1)
            {
                var attribute = content[1..attributeEquals].TrimEnd();
                if (IsIdentifier(attribute))
                {
                    patterns.Add(attribute);
                    inAttribute = true;
                    continue;
                }
            }
            if (!inAttribute)
                patterns.Add("");
        }
    }

    /// <summary>
    ///     Whether <paramref name="key"/> (<c>message</c> for a value, <c>message.attribute</c> for an attribute) is defined here.
    /// </summary>
    public bool HasPattern(string key)
    {
        var dot = key.IndexOf('.');
        var id = dot < 0 ? key : key[..dot];
        var attribute = dot < 0 ? "" : key[(dot + 1)..];
        return _messages.TryGetValue(id, out var patterns) && patterns.Contains(attribute);
    }

    private static bool IsIdentifier(string value)
    {
        if (value.Length == 0 || !char.IsAsciiLetter(value[0]))
            return false;
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-' && character != '_')
                return false;
        }
        return true;
    }
}
