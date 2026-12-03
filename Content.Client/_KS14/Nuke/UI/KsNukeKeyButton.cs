using Content.Client.Resources;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Nuke.UI;

public enum KsNukeKeyColor : byte
{
    Beige,
    Yellow,
    Orange,
}

/// <summary>
///     A chunky bevelled key for the nuke panel. It pops out normally, lights up on hover
///     and sinks in while pressed (or while toggled on, like the anchor key).
/// </summary>
public sealed partial class KsNukeKeyButton : ContainerButton
{
    private const string FontPath = "/Fonts/RobotoMono/RobotoMono-Bold.ttf";

    [Dependency] private IResourceCache _resourceCache = default!;

    // Initialized inline: the ContainerButton constructor calls DrawModeChanged before ours runs.
    private readonly Label _label = new()
    {
        Align = Label.AlignMode.Center,
        VAlign = Label.VAlignMode.Center,
    };

    private KsNukeKeyColor _keyColor = KsNukeKeyColor.Beige;
    private int _fontSize;

    public KsNukeKeyButton()
    {
        IoCManager.InjectDependencies(this);
        AddChild(_label);
        FontSize = 14;
    }

    public string? Text
    {
        get => _label.Text;
        set => _label.Text = value;
    }

    public int FontSize
    {
        get => _fontSize;
        set
        {
            _fontSize = value;
            _label.FontOverride = _resourceCache.GetFont(FontPath, value);
        }
    }

    public KsNukeKeyColor KeyColor
    {
        get => _keyColor;
        set
        {
            _keyColor = value;
            UpdateStyle();
        }
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        UpdateStyle();
    }

    private void UpdateStyle()
    {
        // Resolved here, not injected: the ContainerButton constructor calls DrawModeChanged before ours runs.
        var style = IoCManager.Resolve<IUserInterfaceManager>().GetUIController<KsNukeKeyStyleUIController>()
            .GetStyle(_keyColor, DrawMode);

        StyleBoxOverride = style.Box;
        _label.FontColorOverride = style.TextColor;
    }
}
