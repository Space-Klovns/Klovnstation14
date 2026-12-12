using System.Text;

namespace Content.Server._KS14.TTS;

/// <summary>
///     The letters a spoken line may keep, per <c>klovn.tts.alphabet</c>.
/// </summary>
[Flags]
public enum KsTtsAlphabet : byte
{
    Latin = 1 << 0,
    Cyrillic = 1 << 1,
}

/// <summary>
///     Strips a line down to what a TTS voice can read: the alphabet's letters, ASCII digits, punctuation and single
///         spaces.
/// </summary>
public static class KsTtsTextFilter
{
    public static string Filter(string text, KsTtsAlphabet alphabet)
    {
        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;

        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (!IsKept(character, alphabet))
                continue;

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(character);
        }

        return builder.ToString();
    }

    private static bool IsKept(char character, KsTtsAlphabet alphabet)
    {
        if (char.IsAsciiDigit(character) || char.IsPunctuation(character))
            return true;

        if ((alphabet & KsTtsAlphabet.Latin) != 0 && char.IsAsciiLetter(character))
            return true;

        return (alphabet & KsTtsAlphabet.Cyrillic) != 0 &&
               character is >= 'Ѐ' and <= 'ӿ' &&
               char.IsLetter(character);
    }
}
