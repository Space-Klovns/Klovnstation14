using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Flood.Labels;

/// <summary>
/// Draws short outlined text above places in the world. Subclasses gather it in BeforeDraw.
/// </summary>
public abstract partial class KsFloodLabelOverlay : Overlay
{
    /// <summary>
    /// Font the labels are drawn with.
    /// </summary>
    public static readonly ResPath FontPath = new("/Fonts/NotoSans/NotoSans-Regular.ttf");

    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] protected IUserInterfaceManager UserInterfaceManager = default!;

    /// <summary>
    /// What is drawn this frame, at screen positions.
    /// </summary>
    protected readonly List<(Vector2 Position, string Label, Color Color)> Visible = [];

    private Font? _font;

    protected override void Draw(in OverlayDrawArgs args)
    {
        _font ??= new VectorFont(_resourceCache.GetResource<FontResource>(FontPath), 11);
        var handle = args.ScreenHandle;
        var uiScale = UserInterfaceManager.RootControl.UIScale;
        foreach (var (position, label, color) in Visible)
        {
            var size = handle.GetDimensions(_font, label, uiScale);
            var start = position - new Vector2(size.X / 2f, size.Y + 14f * uiScale);
            handle.DrawString(_font, start + Vector2.One * uiScale, label, uiScale, Color.Black);
            handle.DrawString(_font, start, label, uiScale, color);
        }
    }
}
