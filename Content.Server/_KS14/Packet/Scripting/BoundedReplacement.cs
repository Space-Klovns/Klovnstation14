using System.Text;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// What a script puts in place of the matches of a search, as a function. Jint calls that for each match, so the limits are
/// checked for each, and the size of the result is known before it is made.
/// </summary>
public sealed class BoundedReplacement
{
    private readonly ScriptEngine _engine;
    private readonly Function? _function;
    private readonly string _template = string.Empty;
    private long _bytesLeft;

    private BoundedReplacement(ScriptEngine engine, JsValue replacement)
    {
        _engine = engine;
        _bytesLeft = engine.Limits.Memory;
        if (replacement is Function function)
            _function = function;
        else
            _template = TypeConverter.ToString(replacement);
    }

    /// <summary>
    /// For the built-in functions that take a replacement as their second argument.
    /// </summary>
    /// <param name="text">The text that they search.</param>
    public static void Bound(ScriptEngine engine, JsValue text, JsValue[] arguments)
    {
        if (arguments.Length < 2 || IsSmall(engine, text, arguments[1]))
            return;

        var replacement = new BoundedReplacement(engine, arguments[1]);
        arguments[1] = new ClrFunction(engine.Jint, string.Empty, (_, match) => replacement.Replace(match));
    }

    /// <summary>
    /// Whether there is memory for the result even if everything matches. Then Jint can do it by itself, with less for each match.
    /// </summary>
    private static bool IsSmall(ScriptEngine engine, JsValue text, JsValue replacement)
    {
        return text is JsString searched
               && replacement is JsString template
               && (searched.Length + 1L) * (template.Length + 1L) * sizeof(char) <= engine.Limits.Memory
               && !template.ToString().Contains('$');
    }

    /// <param name="match">The text that matched, that of each group, where it is, the text that was searched, and the named
    /// groups if there are any.</param>
    private JsValue Replace(JsValue[] match)
    {
        _engine.CheckLimits();
        if (_function != null)
        {
            var result = TypeConverter.ToString(BuiltInFunctionGuard.CallFunction(_function, JsValue.Undefined, match));
            Take(result.Length);
            return result;
        }

        if (_template.Contains('$'))
            return FillIn(new Match(match));

        Take(_template.Length);
        return _template;
    }

    private void Take(int length)
    {
        _bytesLeft -= (long)length * sizeof(char);
        if (_bytesLeft < 0)
            throw new MemoryLimitExceededException($"The script asked for a result larger than its {_engine.Limits.Memory} bytes of memory");
    }

    /// <summary>
    /// https://tc39.es/ecma262/#sec-getsubstitution
    /// </summary>
    private string FillIn(Match match)
    {
        var result = new StringBuilder();
        for (var i = 0; i < _template.Length;)
        {
            var next = _template.IndexOf('$', i);
            Append(_template.AsSpan(i, (next < 0 ? _template.Length : next) - i));
            if (next < 0)
                break;

            var length = ReadToken(_template.AsSpan(next), match, out var token);
            Append(token);
            i = next + length;
        }

        return result.ToString();

        void Append(ReadOnlySpan<char> text)
        {
            Take(text.Length);
            result.Append(text);
        }
    }

    /// <param name="rest">The template from a $ on.</param>
    /// <param name="text">What the token stands for, or the $ itself if it isn't one.</param>
    /// <returns>How long the token is.</returns>
    private static int ReadToken(ReadOnlySpan<char> rest, Match match, out ReadOnlySpan<char> text)
    {
        text = "$";
        switch (rest.Length > 1 ? rest[1] : '\0')
        {
            case '$':
                return 2;
            case '&':
                text = match.Matched;
                return 2;
            case '`':
                text = match.Text.AsSpan(0, match.Start);
                return 2;
            case '\'':
                text = match.Text.AsSpan(match.End);
                return 2;
            case '<' when match.NamedGroups is { } groups && rest.IndexOf('>') is > 0 and var end:
                var group = groups.Get(rest[2..end].ToString());
                text = group.IsUndefined() ? string.Empty : TypeConverter.ToString(group);
                return end + 1;
            default:
                return ReadGroupNumber(rest, match, ref text);
        }
    }

    /// <summary>
    /// Two digits, if there are as many groups, or one.
    /// </summary>
    private static int ReadGroupNumber(ReadOnlySpan<char> rest, Match match, ref ReadOnlySpan<char> text)
    {
        for (var digits = 2; digits > 0; digits--)
        {
            if (rest.Length <= digits
                || rest.Slice(1, digits).ContainsAnyExceptInRange('0', '9')
                || int.Parse(rest.Slice(1, digits)) is var number && (number == 0 || number > match.GroupCount))
                continue;

            text = match.GetGroup(number);
            return digits + 1;
        }

        return 1;
    }

    private readonly struct Match
    {
        public readonly int GroupCount;
        public readonly string Matched;
        public readonly string Text;
        public readonly int Start;
        public readonly int End;
        public readonly ObjectInstance? NamedGroups;

        private readonly JsValue[] _arguments;

        public Match(JsValue[] arguments)
        {
            // The start is the only number, and always comes right before the text.
            var textIndex = arguments[^2] is JsNumber ? arguments.Length - 1 : arguments.Length - 2;
            _arguments = arguments;
            GroupCount = textIndex - 2;
            Matched = arguments[0].ToString();
            Text = arguments[textIndex].ToString();
            Start = (int)arguments[textIndex - 1].AsNumber();
            End = (int)Math.Min((long)Start + Matched.Length, Text.Length);
            NamedGroups = arguments[^1] as ObjectInstance;
        }

        /// <param name="number">From one.</param>
        public string GetGroup(int number)
        {
            return _arguments[number].IsUndefined() ? string.Empty : _arguments[number].ToString();
        }
    }
}
