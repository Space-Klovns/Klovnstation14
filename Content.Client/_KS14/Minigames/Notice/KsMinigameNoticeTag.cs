using System.Diagnostics.CodeAnalysis;
using Content.Client._KS14.GhostRoleNotice;
using Content.Shared._KS14.Minigames.Notice;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Minigames.Notice;

/// <summary>
///     <c>[ksminigamenotice="text" action="join" lobby="3"/]</c>: a link in a lobby notice that asks the server to join
///         or view that lobby. It raises a request event rather than a console command, which the console would echo.
/// </summary>
[UsedImplicitly]
public sealed partial class KsMinigameNoticeTag : IMarkupTagHandler
{
    public const string TagName = "ksminigamenotice";
    public const string JoinAction = "join";
    public const string ViewAction = "view";

    private const string BoldFontId = "DefaultBold";

    [Dependency] private IEntityNetworkManager _entityNetworkManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private FontTagHijackHolder _fontTagHijackHolder = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public string Name => TagName;

    public bool TryCreateControl(MarkupNode node, [NotNullWhen(true)] out Control? control)
    {
        // Not TryGetString: a lone lobby id ("3") is parsed as a number rather than a string.
        if (!node.Attributes.TryGetValue("lobby", out var lobbyParameter)
            || !int.TryParse(ParameterText(lobbyParameter), out var lobbyId)
            || !node.Attributes.TryGetValue("action", out var actionParameter))
        {
            control = null;
            return false;
        }

        var action = ParameterText(actionParameter);
        if (action != JoinAction && action != ViewAction)
        {
            control = null;
            return false;
        }

        var label = new KsUnderlinedLabel
        {
            Text = ParameterText(node.Value),
            MouseFilter = Control.MouseFilterMode.Stop,
            FontColorOverride = Color.LightBlue,
            DefaultCursorShape = Control.CursorShape.Hand,
        };

        if (_fontTagHijackHolder.Hijack?.Invoke(BoldFontId, KsGhostRoleFollowTag.FontSize) is { } themedFont)
        {
            label.FontOverride = themedFont;
        }
        else
        {
            var fontPrototype = _prototypeManager.Index<FontPrototype>(BoldFontId);
            label.FontOverride = new VectorFont(_resourceCache.GetResource<FontResource>(fontPrototype.Path), KsGhostRoleFollowTag.FontSize);
        }

        label.OnMouseEntered += _ => label.FontColorOverride = Color.Blue;
        label.OnMouseExited += _ => label.FontColorOverride = Color.LightBlue;
        label.OnKeyBindDown += args =>
        {
            if (args.Function != EngineKeyFunctions.UIClick)
                return;

            if (action == JoinAction)
                _entityNetworkManager.SendSystemNetworkMessage(new KsMinigameNoticeJoinRequestEvent(lobbyId));
            else
                _entityNetworkManager.SendSystemNetworkMessage(new KsMinigameNoticeViewRequestEvent(lobbyId));
            args.Handle();
        };

        control = label;
        return true;
    }

    private static string ParameterText(MarkupParameter parameter)
    {
        return parameter.StringValue ?? parameter.LongValue?.ToString() ?? string.Empty;
    }
}
