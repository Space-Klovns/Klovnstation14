using System.Numerics;
using Content.Client.Resources;
using Content.Shared.Wires;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Windows.Wires;

/// <summary>
///     One wire on the wire panel, laid out, drawn and clicked as the stock panel's: the wire with two contacts over its ends and
///         its letter under them. Clicking the wire cuts or mends it, clicking a contact pulses it. On top of the stock: the
///         wire brightens under the mouse, a cut splits it at the middle and the halves spring apart with copper strands at the
///         loose ends, and the contacts flash when clicked.
/// </summary>
public sealed class KsTguiWireControl : Control
{
    private const string TextureContact = "/Textures/Interface/WireHacking/contact.svg.96dpi.png";
    private static readonly Color ContactColor = Color.FromHex("#E1CA76");

    // The stock panel's geometry.
    private const float BottomContactTop = 60f;
    private const float WireZoneTop = 20f;
    private const float WireZoneBottom = 60f;
    private const float HitBottom = 80f;
    private static readonly Vector2 WirePosition = new(2f, 16f);

    private const float HoverBrighten = 0.15f;

    private static readonly TimeSpan HighlightDuration = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan SnipDuration = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan FlashDuration = TimeSpan.FromSeconds(0.3);

    private readonly WireRender _wire;
    private readonly TextureRect _topContact;
    private readonly TextureRect _bottomContact;

    private bool _hovered;

    private float _cutFrom;
    private float _cutTo;
    private float _cutElapsed;

    private float _flash;

    public event Action? WireClicked;
    public event Action? ContactsClicked;

    /// <summary>
    ///     Whether the wire is cut, as the last state said. The drawing may still be springing towards it.
    /// </summary>
    public bool IsCut { get; private set; }

    /// <summary>
    ///     How far through being cut the drawing is: 0 whole, 1 cut, a little past either end while it springs.
    /// </summary>
    public float CutProgress => _wire.CutProgress;

    public KsTguiWireControl(WireColor color, WireLetter letter, bool isCut, KsTguiWireShape shape, IResourceCache resourceCache)
    {
        IsCut = isCut;
        _cutFrom = _cutTo = isCut ? 1f : 0f;
        _cutElapsed = (float) SnipDuration.TotalSeconds;

        HorizontalAlignment = HAlignment.Center;
        MouseFilter = MouseFilterMode.Stop;
        ToolTip = color.Name();
        MinSize = new Vector2(20f, 102f);

        var layout = new LayoutContainer();
        AddChild(layout);

        var greek = new Label
        {
            Text = letter.Letter().ToString(),
            VerticalAlignment = VAlignment.Bottom,
            HorizontalAlignment = HAlignment.Center,
            Align = Label.AlignMode.Center,
            FontOverride = resourceCache.GetFont("/Fonts/NotoSansDisplay/NotoSansDisplay-Bold.ttf", 12),
            FontColorOverride = Color.Gray,
            ToolTip = letter.Name(),
            MouseFilter = MouseFilterMode.Stop,
        };
        layout.AddChild(greek);
        LayoutContainer.SetAnchorPreset(greek, LayoutContainer.LayoutPreset.BottomWide);
        LayoutContainer.SetGrowVertical(greek, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetGrowHorizontal(greek, LayoutContainer.GrowDirection.Both);

        // Under the contacts, so its ends tuck beneath the plates.
        _wire = new WireRender(color.ColorValue(), shape, resourceCache) { CutProgress = _cutTo };
        layout.AddChild(_wire);
        LayoutContainer.SetPosition(_wire, WirePosition);

        var contactTexture = resourceCache.GetTexture(TextureContact);
        _topContact = new TextureRect { Texture = contactTexture, Modulate = ContactColor };
        layout.AddChild(_topContact);
        LayoutContainer.SetPosition(_topContact, Vector2.Zero);

        _bottomContact = new TextureRect { Texture = contactTexture, Modulate = ContactColor };
        layout.AddChild(_bottomContact);
        LayoutContainer.SetPosition(_bottomContact, new Vector2(0f, BottomContactTop));
    }

    /// <summary>
    ///     Follows a new state. A change springs the wire apart or back together.
    /// </summary>
    public void SetCut(bool isCut)
    {
        if (isCut == IsCut)
            return;

        IsCut = isCut;
        _cutFrom = _wire.CutProgress;
        _cutTo = isCut ? 1f : 0f;
        _cutElapsed = 0f;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        var highlightTarget = _hovered ? 1f : 0f;
        if (!MathHelper.CloseTo(_wire.Highlight, highlightTarget))
        {
            var step = args.DeltaSeconds / (float) HighlightDuration.TotalSeconds;
            _wire.Highlight = _wire.Highlight < highlightTarget
                ? MathF.Min(highlightTarget, _wire.Highlight + step)
                : MathF.Max(highlightTarget, _wire.Highlight - step);
        }

        var snip = (float) SnipDuration.TotalSeconds;
        if (_cutElapsed < snip)
        {
            _cutElapsed = MathF.Min(snip, _cutElapsed + args.DeltaSeconds);
            _wire.CutProgress = _cutFrom + (_cutTo - _cutFrom) * EaseOutBack(_cutElapsed / snip);
        }

        if (_flash > 0f)
        {
            _flash = MathF.Max(0f, _flash - args.DeltaSeconds / (float) FlashDuration.TotalSeconds);
            var contact = Color.InterpolateBetween(ContactColor, Color.White, _flash);
            _topContact.Modulate = contact;
            _bottomContact.Modulate = contact;
        }
    }

    protected override void MouseEntered()
    {
        base.MouseEntered();
        _hovered = true;
    }

    protected override void MouseExited()
    {
        base.MouseExited();
        _hovered = false;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        if (args.RelativePosition.Y > WireZoneTop && args.RelativePosition.Y < WireZoneBottom)
        {
            WireClicked?.Invoke();
        }
        else
        {
            _flash = 1f;
            ContactsClicked?.Invoke();
        }
    }

    protected override bool HasPoint(Vector2 point)
    {
        return base.HasPoint(point) && point.Y <= HitBottom;
    }

    /// <summary>
    ///     CSS's ease-out-back: passes the target by about a tenth and settles, which reads as the ends springing.
    /// </summary>
    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        var a = x - 1f;
        return 1f + c3 * a * a * a + c1 * a * a;
    }

    /// <summary>
    ///     The wire itself: the stock textures, colours, flip and mirror. While cut, the texture is drawn as two halves moved by
    ///         <see cref="KsTguiWireGeometry.HalfTransform"/>, with copper strands out of each loose end.
    /// </summary>
    private sealed class WireRender : Control
    {
        private static readonly string[] TextureNormal =
        [
            "/Textures/Interface/WireHacking/wire_1.svg.96dpi.png",
            "/Textures/Interface/WireHacking/wire_2.svg.96dpi.png",
        ];

        // The stock panel's copper.
        private static readonly Color Copper = Color.Orange;
        private const float StrandLength = 3f;

        // The strands of the top half's loose end, fanned about straight down (away from its contact); the bottom half's
        //     are these turned round.
        private static readonly Vector2[] StrandDirections =
        [
            new Angle(-0.5).RotateVec(Vector2.UnitY),
            Vector2.UnitY,
            new Angle(0.5).RotateVec(Vector2.UnitY),
        ];

        private static readonly UIBox2 TopHalf = new(0f, 0f, KsTguiWireGeometry.TextureWidth, KsTguiWireGeometry.Middle);
        private static readonly UIBox2 BottomHalf = new(0f, KsTguiWireGeometry.Middle, KsTguiWireGeometry.TextureWidth, KsTguiWireGeometry.TextureHeight);
        private static readonly UIBox2 Whole = new(0f, 0f, KsTguiWireGeometry.TextureWidth, KsTguiWireGeometry.TextureHeight);

        private readonly Color _color;
        private readonly KsTguiWireShape _shape;
        private readonly Texture _texture;

        public float CutProgress;

        /// <summary>
        ///     How far the hover brightening is faded in, 0 to 1.
        /// </summary>
        public float Highlight;

        public WireRender(Color color, KsTguiWireShape shape, IResourceCache resourceCache)
        {
            _color = color;
            _shape = shape;
            _texture = resourceCache.GetTexture(TextureNormal[shape.Type]);
            SetSize = new Vector2(KsTguiWireGeometry.TextureWidth, KsTguiWireGeometry.TextureHeight);
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);

            var original = handle.GetTransform();
            var toScreen = KsTguiWireGeometry.TextureToWire(_shape) * Matrix3x2.CreateScale(UIScale) * original;
            var color = Color.InterpolateBetween(_color, Color.White, HoverBrighten * Highlight);

            // A mend's overshoot past 0 is drawn whole too: its halves would only push into each other.
            if (CutProgress <= 0f)
            {
                handle.SetTransform(toScreen);
                handle.DrawTextureRect(_texture, Whole, color);
                handle.SetTransform(original);
                return;
            }

            DrawHalf(handle, toScreen, top: true, color);
            DrawHalf(handle, toScreen, top: false, color);
            handle.SetTransform(original);
        }

        private void DrawHalf(DrawingHandleScreen handle, Matrix3x2 toScreen, bool top, Color color)
        {
            handle.SetTransform(KsTguiWireGeometry.HalfTransform(top, CutProgress) * toScreen);
            var half = top ? TopHalf : BottomHalf;
            handle.DrawTextureRectRegion(_texture, half, half, color);

            // In the half's own space the loose end is where the squiggle crosses the middle row; the strands fan away from
            //     the contact end, growing as the halves part.
            var end = new Vector2(KsTguiWireGeometry.CrossingX(_shape.Type), KsTguiWireGeometry.Middle);
            var away = top ? 1f : -1f;
            var length = away * StrandLength * Math.Clamp(CutProgress, 0f, 1f);
            var root = end - new Vector2(0f, away);
            foreach (var direction in StrandDirections)
            {
                handle.DrawLine(root, end + direction * length, Copper);
            }
        }
    }
}
