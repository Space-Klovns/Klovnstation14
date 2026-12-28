using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.WordFilter;

/// <summary>
///     Matches <see cref="WordFilterPrototype"/>s against chat text and replaces what they find.
/// </summary>
/// <remarks>
///     Each filter is run against five forms of the message:
///     <list type="bullet">
///         <item>the raw text, so a pattern may still rely on punctuation;</item>
///         <item>a Latin skeleton: lowercased, accents and zero-width characters dropped, Cyrillic and Greek
///             look-alikes and leetspeak turned into Latin letters, punctuation inside a word dropped
///             (<c>n.i-g</c>) and runs of single spaced-out letters joined (<c>n i g</c>);</item>
///         <item>a Cyrillic skeleton built the same way, with Latin look-alikes turned into Cyrillic;</item>
///         <item>both skeletons again with words of one or two letters joined to their neighbours (<c>ra pe</c>,
///             <c>rap e</c>).</item>
///     </list>
///     Every skeleton character remembers the span of the original text it came from, so a match is replaced
///     in the original message: the player's own spelling, punctuation and script survive everywhere else.
/// </remarks>
public sealed partial class WordFilterSystem : EntitySystem
{
    private static readonly Dictionary<char, char> LatinMap = new()
    {
        // Cyrillic
        { 'а', 'a' }, { 'в', 'b' }, { 'с', 'c' }, { 'е', 'e' }, { 'ё', 'e' }, { 'н', 'h' }, { 'і', 'i' },
        { 'к', 'k' }, { 'м', 'm' }, { 'о', 'o' }, { 'р', 'p' }, { 'т', 't' }, { 'х', 'x' }, { 'у', 'y' },
        { 'ѕ', 's' }, { 'ј', 'j' }, { 'ԁ', 'd' }, { 'ԛ', 'q' }, { 'ԝ', 'w' },
        // Greek
        { 'α', 'a' }, { 'β', 'b' }, { 'ε', 'e' }, { 'ι', 'i' }, { 'κ', 'k' }, { 'ο', 'o' }, { 'ρ', 'p' },
        { 'τ', 't' }, { 'χ', 'x' }, { 'υ', 'u' }, { 'ν', 'v' },
        // Leetspeak
        { '0', 'o' }, { '1', 'i' }, { '3', 'e' }, { '4', 'a' }, { '5', 's' }, { '7', 't' }, { '9', 'g' },
        { '@', 'a' }, { '$', 's' }, { '€', 'e' }, { '£', 'l' },
    };

    private static readonly Dictionary<char, char> CyrillicMap = new()
    {
        // Latin
        { 'a', 'а' }, { 'b', 'в' }, { 'c', 'с' }, { 'e', 'е' }, { 'h', 'н' }, { 'k', 'к' }, { 'm', 'м' },
        { 'n', 'п' }, { 'o', 'о' }, { 'p', 'р' }, { 'r', 'г' }, { 't', 'т' }, { 'u', 'и' }, { 'x', 'х' },
        { 'y', 'у' }, { 'i', 'и' },
        { 'ё', 'е' }, { 'і', 'и' }, { 'ї', 'и' }, { 'є', 'е' },
        // Leetspeak
        { '0', 'о' }, { '1', 'и' }, { '3', 'з' }, { '4', 'ч' }, { '6', 'б' }, { '@', 'а' },
    };

    /// <summary>
    ///     Characters that only count as a letter when another letter follows them, so that
    ///         sentence punctuation (<c>hey!</c>) doesn't glue itself onto a word.
    /// </summary>
    private static readonly Dictionary<char, char> InnerOnlyLatinMap = new()
    {
        { '!', 'i' }, { '|', 'l' }, { '+', 't' },
    };

    /// <summary>
    ///     The longest word the fragment-joined skeleton glues to its neighbours.
    /// </summary>
    private const int MaxFragmentLength = 2;

    /// <summary>
    ///     The most tokens the fragment-joined skeleton glues into one word.
    /// </summary>
    private const int MaxFragmentRun = 3;

    private readonly Dictionary<WordFilterCategory, List<WordFilterCacheDatum>> _cache = [];

    public override void Initialize()
    {
        base.Initialize();

        UpdateCache();
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<WordFilterPrototype>())
            return;

        UpdateCache();
    }

    private void UpdateCache()
    {
        _cache.Clear();

        foreach (var filterPrototype in ProtoMan.EnumeratePrototypes<WordFilterPrototype>())
        {
            var replacement = filterPrototype.Replacement ?? "";
            var capitalisedReplacement = replacement.Length == 0
                ? ""
                : new StringBuilder(replacement).Replace(replacement[0], char.ToUpperInvariant(replacement[0]), 0, 1).ToString(); // char + string compiles to a ReadOnlySpan ctor, which the sandbox refuses

            var datum = new WordFilterCacheDatum(filterPrototype.Matcher, replacement, capitalisedReplacement);
            _cache.GetOrNew(filterPrototype.Category).Add(datum);
        }
    }

    /// <returns>True if any filter of the category matches the message.</returns>
    public bool AnyFilterMatches(string message, WordFilterCategory category)
    {
        if (string.IsNullOrEmpty(message) || !_cache.TryGetValue(category, out var cacheData))
            return false;

        var skeletons = BuildSkeletons(message);
        foreach (var cacheDatum in cacheData)
        {
            if (cacheDatum.Matcher.IsMatch(message))
                return true;

            foreach (var skeleton in skeletons)
            {
                if (cacheDatum.Matcher.IsMatch(skeleton.Text))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Replaces everything the category's filters match, keeping the rest of the message as written.
    /// </summary>
    /// <returns>Whether the message was modified.</returns>
    public bool FilterAndReplaceString(ref string message, WordFilterCategory category)
    {
        if (string.IsNullOrEmpty(message) || !_cache.TryGetValue(category, out var cacheData))
            return false;

        var oldMessage = message;
        Skeleton[]? skeletons = null;
        var spans = new List<(int Start, int End)>();

        foreach (var cacheDatum in cacheData)
        {
            skeletons ??= BuildSkeletons(message);

            spans.Clear();
            foreach (Match match in cacheDatum.Matcher.Matches(message))
            {
                if (match.Length > 0)
                    spans.Add((match.Index, match.Index + match.Length));
            }

            foreach (var skeleton in skeletons)
                CollectSkeletonMatches(cacheDatum.Matcher, skeleton, spans);

            if (spans.Count == 0)
                continue;

            message = ReplaceSpans(message, spans, cacheDatum);

            // The text changed, so the skeletons are rebuilt for the next filter.
            skeletons = null;
        }

        return oldMessage != message;
    }

    private static void CollectSkeletonMatches(Regex matcher, Skeleton skeleton, List<(int Start, int End)> spans)
    {
        foreach (Match match in matcher.Matches(skeleton.Text))
        {
            if (match.Length == 0)
                continue;

            var first = match.Index;
            var last = match.Index + match.Length - 1;
            spans.Add((skeleton.Starts[first], Math.Max(skeleton.Starts[first], skeleton.Ends[last])));
        }
    }

    private static string ReplaceSpans(string message, List<(int Start, int End)> spans, WordFilterCacheDatum cacheDatum)
    {
        spans.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));

        var builder = new StringBuilder(message.Length);
        var cursor = 0;
        foreach (var (start, end) in spans)
        {
            // Overlapping or nested in a span already replaced.
            if (start < cursor)
                continue;

            builder.Append(message, cursor, start - cursor);
            builder.Append(ChooseReplacement(message.Substring(start, end - start), cacheDatum));
            cursor = end;
        }

        builder.Append(message, cursor, message.Length - cursor);
        return builder.ToString();
    }

    /// <summary>
    ///     Keeps the case of what was written: all caps stays all caps, a capital first letter stays capital.
    /// </summary>
    private static string ChooseReplacement(string matched, WordFilterCacheDatum cacheDatum)
    {
        if (cacheDatum.Replacement.Length == 0)
            return "";

        var letters = 0;
        var upper = 0;
        var firstUpper = false;
        foreach (var character in matched)
        {
            if (!char.IsLetter(character))
                continue;

            if (char.IsUpper(character))
            {
                if (letters == 0)
                    firstUpper = true;

                upper++;
            }

            letters++;
        }

        if (letters > 1 && upper == letters)
            return cacheDatum.Replacement.ToUpperInvariant();

        return firstUpper ? cacheDatum.ReplacementCapitalised : cacheDatum.Replacement;
    }

    /// <summary>
    ///     Builds a normalised form of the message for matching. See the class remarks.
    /// </summary>
    /// <summary>
    ///     Latin and Cyrillic skeletons, each once as written and once with short fragments joined to their
    ///         neighbours (<c>ra pe</c>, <c>rap e</c>).
    /// </summary>
    private static Skeleton[] BuildSkeletons(string message)
    {
        return
        [
            BuildSkeleton(message, latin: true, joinFragments: false),
            BuildSkeleton(message, latin: false, joinFragments: false),
            BuildSkeleton(message, latin: true, joinFragments: true),
            BuildSkeleton(message, latin: false, joinFragments: true),
        ];
    }

    /// <param name="joinFragments">
    ///     Instead of the words as written, write every run of up to <see cref="MaxFragmentRun"/> words where each
    ///         join touches a word of at most <see cref="MaxFragmentLength"/> letters, as a word of its own.
    /// </param>
    private static Skeleton BuildSkeleton(string message, bool latin, bool joinFragments)
    {
        // 1. Map each original character to zero or one normalised characters, remembering where it came from.
        var units = new List<(char Character, bool IsLetter, bool IsSpace, int Start, int End)>(message.Length);
        var map = latin ? LatinMap : CyrillicMap;

        for (var i = 0; i < message.Length; i++)
        {
            var original = message[i];
            var category = char.GetUnicodeCategory(original);

            // Zero-width characters, joiners and combining accents are dropped outright.
            if (category is UnicodeCategory.Format or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
            {
                if (units.Count > 0)
                    units[^1] = units[^1] with { End = i + 1 };

                continue;
            }

            // One character written as two chars, such as an emoji or a mathematical letter.
            var isPair = char.IsSurrogatePair(message, i);
            var end = i + (isPair ? 2 : 1);
            var character = char.ToLowerInvariant(isPair ? ToPlainLetter(message.Substring(i, 2)) : StripAccent(original));

            if (map.TryGetValue(character, out var mapped))
                character = mapped;
            else if (latin &&
                InnerOnlyLatinMap.TryGetValue(character, out var innerMapped) &&
                end < message.Length &&
                char.IsLetter(message, end))
            {
                character = innerMapped;
            }

            var isLetter = char.IsLetter(character);
            var isSpace = !isLetter && char.IsWhiteSpace(character);
            units.Add((character, isLetter, isSpace, i, end));
            i = end - 1;
        }

        // 2. Split into words: letters joined across in-word punctuation (n.i.g, n-i-g, n*g).
        var wordResumes = FindWhereWordsResume(units);
        var words = new List<List<int>>();
        List<int>? current = null;
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units[i];
            if (unit.IsLetter)
            {
                if (current == null)
                {
                    current = new List<int>();
                    words.Add(current);
                }

                current.Add(i);
                continue;
            }

            if (unit.IsSpace || current == null)
            {
                current = null;
                continue;
            }

            // Punctuation: a word continues across it only if a letter follows without whitespace.
            if (!wordResumes[i])
                current = null;
        }

        // 3. Join runs of single-letter words (n i g g e r) into tokens.
        var tokens = new List<List<int>>(words.Count);
        for (var w = 0; w < words.Count; w++)
        {
            var joined = w > 0 && words[w].Count == 1 && words[w - 1].Count == 1 &&
                (IsSingleRun(words, w - 1) || IsSingleRun(words, w));

            if (joined)
                tokens[^1].AddRange(words[w]);
            else
                tokens.Add(new List<int>(words[w]));
        }

        // 4. Write the skeleton out: the tokens themselves, or every short run of tokens glued at fragments.
        var text = new StringBuilder(message.Length);
        var starts = new List<int>(message.Length);
        var ends = new List<int>(message.Length);

        void AppendToken(int first, int last)
        {
            if (text.Length > 0)
            {
                var originalIndex = units[tokens[first][0]].Start;
                text.Append(' ');
                starts.Add(originalIndex);
                ends.Add(originalIndex);
            }

            for (var t = first; t <= last; t++)
            {
                foreach (var unitIndex in tokens[t])
                {
                    var unit = units[unitIndex];
                    text.Append(unit.Character);
                    starts.Add(unit.Start);
                    ends.Add(unit.End);
                }
            }
        }

        for (var t = 0; t < tokens.Count; t++)
        {
            if (!joinFragments)
            {
                AppendToken(t, t);
                continue;
            }

            // Each glued run is its own word, so filters bounded by \b still see where it starts and ends:
            //      "will ra pe you" gives "willra willrape rape rapeyou peyou", not "willrapeyou".
            for (var last = t + 1; last < tokens.Count && last - t < MaxFragmentRun; last++)
            {
                if (tokens[last].Count > MaxFragmentLength && tokens[last - 1].Count > MaxFragmentLength)
                    break;

                AppendToken(t, last);
            }
        }

        return new Skeleton(text.ToString(), starts, ends);
    }

    /// <summary>
    ///     For each unit, whether a letter comes after it before any whitespace does.
    /// </summary>
    private static bool[] FindWhereWordsResume(List<(char Character, bool IsLetter, bool IsSpace, int Start, int End)> units)
    {
        // Backwards, in one pass: looking ahead from each unit takes seconds on a long run of punctuation.
        var resumes = new bool[units.Count];
        for (var i = units.Count - 2; i >= 0; i--)
        {
            var next = units[i + 1];
            resumes[i] = next.IsLetter || !next.IsSpace && resumes[i + 1];
        }

        return resumes;
    }

    /// <summary>
    ///     Whether this single-letter word belongs to a run of at least two of them.
    /// </summary>
    private static bool IsSingleRun(List<List<int>> words, int index)
    {
        return words[index].Count == 1 &&
            (index > 0 && words[index - 1].Count == 1 || index + 1 < words.Count && words[index + 1].Count == 1);
    }

    private static char StripAccent(char character)
    {
        // Plain ASCII and Cyrillic are left alone; й and ё must not lose their marks here.
        if (character < 0x80 || character is >= '\u0400' and <= '\u04FF')
            return character;

        // Only letters have accents, and Normalize throws on what is no character by itself, such as half of an emoji.
        if (!char.IsLetter(character))
            return character;

        var decomposed = character.ToString().Normalize(NormalizationForm.FormD);
        return decomposed.Length > 0 ? decomposed[0] : character;
    }

    /// <summary>
    ///     The ordinary letter that a character made of two chars is a fancy form of (𝐫 is an r), or its first half, which
    ///         counts as punctuation.
    /// </summary>
    private static char ToPlainLetter(string pair)
    {
        if (!char.IsLetter(pair, 0))
            return pair[0];

        return pair.Normalize(NormalizationForm.FormKD)[0];
    }

    private sealed record class Skeleton(string Text, List<int> Starts, List<int> Ends);

    /// <param name="Replacement">May be empty.</param>
    /// <param name="ReplacementCapitalised">May be empty.</param>
    private sealed record class WordFilterCacheDatum(Regex Matcher, string Replacement, string ReplacementCapitalised);
}
