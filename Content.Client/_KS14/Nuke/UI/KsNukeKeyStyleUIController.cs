using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Utility;
using static Robust.Client.UserInterface.Controls.BaseButton;

namespace Content.Client._KS14.Nuke.UI;

/// <summary>
///     The boxes and text colours of <see cref="KsNukeKeyButton"/>: every key of a colour shares one box per draw mode, the
///         way stylesheet buttons share theirs. Held per client rather than in a static, because integration tests run
///         several clients in one process, each on its own thread, and a shared dictionary filled by two at once breaks.
/// </summary>
public sealed class KsNukeKeyStyleUIController : UIController
{
    private static readonly Color DisabledTint = Color.FromHex("#A8A595");

    private readonly Dictionary<(KsNukeKeyColor, DrawModeEnum), (KsBevelStyleBox Box, Color TextColor)> _styles = new();

    /// <summary>
    ///     The client this controller belongs to, so that a debug build catches one being used by another client.
    /// </summary>
    private readonly IUserInterfaceManager _owner = IoCManager.Resolve<IUserInterfaceManager>();

    public (KsBevelStyleBox Box, Color TextColor) GetStyle(KsNukeKeyColor keyColor, DrawModeEnum drawMode)
    {
        DebugTools.Assert(IoCManager.Resolve<IUserInterfaceManager>() == _owner,
            "A nuke key style cache is used by a client other than the one it belongs to.");

        var key = (keyColor, drawMode);
        if (!_styles.TryGetValue(key, out var style))
        {
            style = BuildStyle(keyColor, drawMode);
            _styles.Add(key, style);
        }

        return style;
    }

    private static (KsBevelStyleBox Box, Color TextColor) BuildStyle(KsNukeKeyColor keyColor, DrawModeEnum drawMode)
    {
        var (face, highlight, shadow, hover, text) = keyColor switch
        {
            KsNukeKeyColor.Yellow => ("#9E9A00", "#F2EE0E", "#4F4D00", "#B5B10A", "#1E1D00"),
            KsNukeKeyColor.Orange => ("#C4651C", "#F59A3A", "#62300A", "#D8772C", "#241000"),
            _ => ("#E8E4C9", "#FFFFFF", "#8C8875", "#F7F6EE", "#2F2E26"),
        };

        var box = new KsBevelStyleBox
        {
            Face = Color.FromHex(face),
            Highlight = Color.FromHex(highlight),
            Shadow = Color.FromHex(shadow),
        };
        var textColor = Color.FromHex(text);

        switch (drawMode)
        {
            case DrawModeEnum.Hover:
                box.Face = Color.FromHex(hover);
                break;
            case DrawModeEnum.Pressed:
                (box.Highlight, box.Shadow) = (box.Shadow, box.Highlight);
                break;
            case DrawModeEnum.Disabled:
                box.Face = Color.InterpolateBetween(box.Face, DisabledTint, 0.6f);
                box.Highlight = Color.InterpolateBetween(box.Highlight, DisabledTint, 0.6f);
                box.Shadow = Color.InterpolateBetween(box.Shadow, DisabledTint, 0.6f);
                textColor = Color.InterpolateBetween(textColor, DisabledTint, 0.6f);
                break;
        }

        return (box, textColor);
    }
}
