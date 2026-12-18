using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.WordFilter;
using Content.Shared.Chat;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._KS14.ChatFilter;

/// <summary>
///     Applies the server-side word filters: <see cref="WordFilterCategory.Prohibited"/> blocks a message,
///         <see cref="WordFilterCategory.Normal"/> rewrites it. Slurs are filtered on each client instead.
/// </summary>
public sealed partial class KsChatFilterSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private WordFilterSystem _wordFilterSystem = default!;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.WordFilterEnabled, value => _enabled = value, true);
    }

    // IC; prohibit words
    [SubscribeLocalEvent]
    private void OnBeforeMessageSent(ref KsBeforeMessageSentEvent args)
    {
        if (args.Cancelled)
            return;

        if (IsProhibited(args.Session, args.Message))
            args.Cancelled = true;
    }

    // IC; modify words
    [SubscribeLocalEvent]
    private void OnSanitiseMessage(ref KsSanitiseMessageEvent args)
    {
        var message = args.Message;
        if (!TryRewrite(args.Session, ref message))
            return;

        args.Message = message;
    }

    /// <summary>
    ///     Runs every server-side filter over an OOC message.
    /// </summary>
    /// <returns>False if the message must not be sent.</returns>
    public bool TryFilterOoc(ICommonSession session, ref string message)
    {
        if (IsProhibited(session, message))
            return false;

        TryRewrite(session, ref message);
        return true;
    }

    private bool IsProhibited(ICommonSession session, string message)
    {
        if (!_enabled || !_wordFilterSystem.AnyFilterMatches(message, WordFilterCategory.Prohibited))
            return false;

        SendMessage(session, "ks-word-filter-prohibited");
        return true;
    }

    private bool TryRewrite(ICommonSession session, ref string message)
    {
        if (!_enabled || !_wordFilterSystem.FilterAndReplaceString(ref message, WordFilterCategory.Normal))
            return false;

        SendMessage(session, "ks-word-filter-warn");
        return true;
    }

    private void SendMessage(ICommonSession session, LocId locId)
    {
        var message = Loc.GetString(locId);
        var wrappedMessage = Loc.GetString("chat-manager-server-wrap-message", ("message", FormattedMessage.EscapeText(message)));
        _chatManager.ChatMessageToOne(ChatChannel.Server, message, wrappedMessage, default, false, session.Channel, colorOverride: Color.Purple);
    }
}
