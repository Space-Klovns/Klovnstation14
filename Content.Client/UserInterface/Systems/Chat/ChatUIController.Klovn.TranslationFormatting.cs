using Content.Shared._KS14.WordFilter;
using Content.Shared.Chat;
using Content.Shared.Roles.RoleCodeword;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController
{
    /// <summary>
    ///     Puts a translation where the message's own text is in <paramref name="template"/>, its wrapped line without
    ///         highlights (which split the text), and highlights the result. False, changing nothing, if it isn't in there.
    /// </summary>
    private bool KsTrySwapBody(ChatMessage message, string template, string translated)
    {
        var original = FormattedMessage.EscapeText(message.Message);
        var index = template.LastIndexOf(original, StringComparison.Ordinal);
        if (index < 0)
            return false;

        // The translator is given the uncensored text: censored here, as the original line was.
        if (_ksSlurFilterEnabled && _wordFilterSystem != null)
            _wordFilterSystem.FilterAndReplaceString(ref translated, WordFilterCategory.Slur);

        message.WrappedMessage = template[..index] + FormattedMessage.EscapeText(translated) + template[(index + original.Length)..];
        message.Message = translated;
        KsApplyChatHighlights(message);
        return true;
    }

    // UPSTREAM-BS-TRANSLATION-001: reuse normal decoration after rebuilding a hidden translation from its template.
    private void KsApplyChatHighlights(ChatMessage msg)
    {
        // Color any words chosen by the client.
        foreach (var highlight in _highlights)
        {
            msg.WrappedMessage = SharedChatSystem.InjectTagAroundString(msg, highlight, "color", _highlightsColor);
        }

        // Color any codewords for minds that have roles that use them
        if (_player.LocalUser != null && _mindSystem != null && _roleCodewordSystem != null)
        {
            if (_mindSystem.TryGetMind(_player.LocalUser.Value, out var mindId) && _ent.TryGetComponent(mindId, out RoleCodewordComponent? codewordComp))
            {
                foreach (var (_, codewordData) in codewordComp.RoleCodewords)
                {
                    foreach (string codeword in codewordData.Codewords)
                        msg.WrappedMessage = SharedChatSystem.InjectTagAroundString(msg, codeword, "color", codewordData.Color.ToHex());
                }
            }
        }
    }
}
