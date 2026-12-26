using System.Numerics;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.UserInterface.Controls;
using Content.Client.Stylesheets;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The exfil panel, at the top of the game screen while the local player is in a raid. Folded, it is a small tab
///         with an exit glyph and the time to the damping pulse (unless the player turned that off); opened, by itself
///         now and then or by a click, a panel slides out under it listing the raid's extraction points as numbered
///         rows with their status and, for those found, how far
///         and which way they are, the nearest usable one marked. A row flashes when its status changes. Dumb: <see cref="Apply"/> is given the state every frame, and
///         <see cref="KsRaidExfilHudFolding"/> decides when it is open.
/// </summary>
public sealed partial class KsRaidExfilHudControl : PanelContainer
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;

    private static readonly Color PanelColor = Color.FromHex("#191f26").WithAlpha(0.92f);
    private static readonly Color RowColor = Color.FromHex("#242c35");
    private static readonly Color RowAlternateColor = Color.FromHex("#1e252d");
    private static readonly Color HeaderColor = Color.FromHex("#8BE04E");
    private static readonly Color NumberColor = Color.FromHex("#C9D3DC");

    /// <summary>
    ///     How fast the panel slides, as a share of its height a second.
    /// </summary>
    private const float SlideSpeed = 5f;

    private static readonly Color NearestRowColor = Color.FromHex("#2c4a22");

    /// <summary>
    ///     How wide the panel is where there is room, and the least it goes down to beside something else.
    /// </summary>
    private const float WideWidth = 530f;
    private const float NarrowWidth = 440f;

    /// <summary>
    ///     The space kept between the panel and what it is placed next to.
    /// </summary>
    private const float Gap = 10f;

    /// <summary>
    ///     How much of a row's own colour a flash covers at its strongest.
    /// </summary>
    private const float FlashOpacity = 0.65f;

    private readonly KsRaidExfilHudFolding _folding = new();
    private readonly KsRaidExfilRowFlashes _flashes = new();
    private readonly KsRaidExfilIcon _icon = new() { Color = HeaderColor };
    private readonly Label _tabLabel = new() { Text = Loc.GetString("ks-exfil-hud-tab"), FontColorOverride = Color.White, StyleClasses = { StyleClass.LabelHeadingBigger } };
    private readonly Label _timerLabel = new() { FontColorOverride = Color.White, StyleClasses = { StyleClass.LabelHeadingBigger } };
    private readonly BoxContainer _rows = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 1 };
    private readonly BoxContainer _body = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, VerticalAlignment = VAlignment.Top };
    private readonly List<RowControls> _rowControls = new();
    private readonly Control _bodyClip = new() { RectClipContent = true, Visible = false };

    private bool _showTimer = true;
    private int _shownRevision = -1;
    private float _openness;

    /// <summary>
    ///     The slide's progress: 0 folded, 1 fully open.
    /// </summary>
    public float Openness => _openness;

    public bool IsOpen => _folding.IsOpen(_gameTiming.RealTime);

    public KsRaidExfilHudControl()
    {
        IoCManager.InjectDependencies(this);

        MouseFilter = MouseFilterMode.Stop;
        ToolTip = Loc.GetString("ks-exfil-hud-tooltip");
        MinWidth = WideWidth;
        HorizontalAlignment = HAlignment.Right;
        VerticalAlignment = VAlignment.Top;

        // Held by its top right corner: whatever it grows to, it grows away from what is right of it.
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.TopRight);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Begin);
        Visible = false;
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = PanelColor,
            BorderColor = Color.FromHex("#3d5a2c"),
            BorderThickness = new Thickness(1f),
        };

        var root = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        AddChild(root);

        var tab = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 12,
            Margin = new Thickness(12, 9, 12, 9),
        };
        tab.AddChild(_icon);
        tab.AddChild(_tabLabel);
        tab.AddChild(new Control { HorizontalExpand = true });
        tab.AddChild(_timerLabel);
        root.AddChild(tab);

        var header = new Label
        {
            Text = Loc.GetString("ks-exfil-hud-header"),
            FontColorOverride = HeaderColor,
            StyleClasses = { StyleClass.LabelHeading },
            Margin = new Thickness(12, 6, 12, 6),
        };
        _body.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#12171c") },
            Children = { header },
        });
        _body.AddChild(_rows);
        _bodyClip.AddChild(_body);
        root.AddChild(_bodyClip);
    }

    // The configuration manager outlives the game screen, so the subscription lasts only while this is on it.
    protected override void EnteredTree()
    {
        base.EnteredTree();
        _configurationManager.OnValueChanged(KsCCVars.ExtractionHudPulseTimer, OnTimerSettingChanged, invokeImmediately: true);
    }

    protected override void ExitedTree()
    {
        _configurationManager.UnsubValueChanged(KsCCVars.ExtractionHudPulseTimer, OnTimerSettingChanged);
        base.ExitedTree();
    }

    private void OnTimerSettingChanged(bool shown)
    {
        _showTimer = shown;
        _timerLabel.Visible = shown;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _folding.Toggle(_gameTiming.RealTime);
        args.Handle();
    }

    /// <summary>
    ///     Shows the state, or hides the panel for null (the local player is not in a raid). Called every frame.
    /// </summary>
    public void Apply(KsRaidExfilHudView? view, float frameTime)
    {
        var now = _gameTiming.RealTime;
        _folding.Update(now, view?.MapUid, view?.Revision ?? 0);

        if (view is not { } shown)
        {
            Visible = false;
            _openness = 0f;
            _bodyClip.Visible = false;
            _shownRevision = -1;
            _flashes.Clear();
            return;
        }

        Visible = true;
        if (_shownRevision != shown.Revision)
        {
            _shownRevision = shown.Revision;
            Populate(shown.Rows);
            _flashes.Update(now, shown.MapUid, shown.Rows);
        }

        UpdateTimer(shown);

        var target = _folding.IsOpen(now) ? 1f : 0f;
        _openness = target > _openness
            ? MathF.Min(target, _openness + SlideSpeed * frameTime)
            : MathF.Max(target, _openness - SlideSpeed * frameTime);

        var wasShown = _bodyClip.Visible;
        _bodyClip.Visible = _openness > 0.001f;
        if (!_bodyClip.Visible)
            return;

        // An opening panel shows every name from its start.
        if (!wasShown)
        {
            foreach (var row in _rowControls)
                row.Name.Restart();
        }

        UpdateRows(shown, now);

        // Slides out to what the rows need, clipped, and fades in with it.
        _body.Measure(new Vector2(Size.X, float.PositiveInfinity));
        var eased = _openness * _openness * (3f - 2f * _openness);
        _bodyClip.SetHeight = _body.DesiredSize.Y * eased;
        _bodyClip.Modulate = Color.White.WithAlpha(eased);
    }

    /// <summary>
    ///     Puts the panel's top right corner left of <paramref name="leftOf"/> (or at the right edge of its parent, for
    ///         null), level with the top of <paramref name="levelWith"/>. It narrows to stay beside
    ///         <paramref name="clearOf"/>, which has the left of the screen, and goes below that where even so it has no
    ///         room. Called every
    ///         frame, as any of them may move without an event to say so; does nothing while they stay put.
    /// </summary>
    public void Place(Control? leftOf, Control levelWith, Control? clearOf)
    {
        if (Parent is not { } parent)
            return;

        var origin = parent.GlobalPosition;
        var right = (leftOf == null ? parent.Size.X : leftOf.GlobalPosition.X - origin.X) - Gap;
        var top = levelWith.GlobalPosition.Y - origin.Y;
        var room = right - Gap;

        if (clearOf is { VisibleInTree: true, Size: { X: > 0f, Y: > 0f } })
        {
            var clearEnd = clearOf.GlobalPosition + clearOf.Size - origin;
            var roomBeside = right - clearEnd.X - Gap;
            if (roomBeside >= NarrowWidth || top >= clearEnd.Y + Gap)
                room = roomBeside;
            else
                top = clearEnd.Y + Gap;
        }

        MinWidth = Math.Clamp(room, NarrowWidth, WideWidth);

        // From the parent's right edge, so that a resized window moves the panel with it at once.
        var marginRight = right - parent.Size.X;
        if (MathHelper.CloseTo(GetValue<float>(LayoutContainer.MarginRightProperty), marginRight)
            && MathHelper.CloseTo(GetValue<float>(LayoutContainer.MarginTopProperty), top))
        {
            return;
        }

        LayoutContainer.SetMarginLeft(this, marginRight);
        LayoutContainer.SetMarginRight(this, marginRight);
        LayoutContainer.SetMarginTop(this, top);
        LayoutContainer.SetMarginBottom(this, top);
    }

    private void UpdateTimer(KsRaidExfilHudView view)
    {
        if (!_showTimer)
            return;

        if (view.Purging)
        {
            _timerLabel.Text = Loc.GetString("ks-exfil-hud-purging");
            _timerLabel.FontColorOverride = KsTguiPalettes.Bad;
            return;
        }

        if (view.PulseRemaining is not { } remaining)
        {
            _timerLabel.Text = string.Empty;
            return;
        }

        var (minutes, seconds) = KsRaidTime.SplitTime(remaining);
        _timerLabel.Text = Loc.GetString("ks-exfil-hud-pulse", ("time", $"{minutes:D2}:{seconds:D2}"));
        _timerLabel.FontColorOverride = remaining < TimeSpan.FromMinutes(1) ? KsTguiPalettes.Bad : Color.White;
    }

    private void Populate(IReadOnlyList<KsRaidExfilRow> rows)
    {
        _rows.RemoveAllChildren();
        _rowControls.Clear();
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var line = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Horizontal,
                SeparationOverride = 14,
                Margin = new Thickness(12, 6, 12, 6),
            };
            var number = new Label
            {
                Text = Loc.GetString("ks-exfil-hud-exit", ("number", row.Number)),
                FontColorOverride = NumberColor,
                StyleClasses = { StyleClass.LabelHeading },
                MinWidth = 80,
            };
            line.AddChild(number);

            // The name has what room the number and the status leave, and scrolls where that is too little.
            var name = new KsMarqueeLabel { HorizontalExpand = true, VerticalAlignment = VAlignment.Center };
            name.Label.Text = row.Name;
            name.Label.FontColorOverride = row.State == KsRaidExfilStatus.Unknown ? KsTguiPalettes.TextDim : Color.White;
            name.Label.AddStyleClass(StyleClass.FontLarge);
            line.AddChild(name);

            var status = new Label
            {
                Text = row.Status,
                FontColorOverride = StatusColor(row.State),
                StyleClasses = { StyleClass.LabelHeading },
                HorizontalAlignment = HAlignment.Right,
            };
            line.AddChild(status);

            // Both keep their room in a row with nothing to say, so the columns line up.
            var distance = new Label
            {
                StyleClasses = { StyleClass.LabelHeading },
                MinWidth = 52,
                Align = Label.AlignMode.Right,
            };
            var arrow = new KsRaidExfilArrow();
            line.AddChild(distance);
            line.AddChild(arrow);

            var background = new StyleBoxFlat { BackgroundColor = GetRowColor(index) };
            _rows.AddChild(new PanelContainer { PanelOverride = background, Children = { line } });
            _rowControls.Add(new RowControls(background, number, name, status, distance, arrow));
        }
    }

    private static Color GetRowColor(int index)
    {
        return index % 2 == 0 ? RowColor : RowAlternateColor;
    }

    /// <summary>
    ///     How far and which way each found exit is from where the player now stands, and which usable one is
    ///         nearest; and the flash of those that changed.
    /// </summary>
    private void UpdateRows(KsRaidExfilHudView view, TimeSpan now)
    {
        var nearest = KsRaidExfilGuidance.GetNearestUsable(view.Rows, view.ViewerPosition);
        for (var index = 0; index < _rowControls.Count; index++)
        {
            var controls = _rowControls[index];
            var isNearest = index == nearest;
            var color = isNearest ? HeaderColor : NumberColor;
            var backgroundColor = isNearest ? NearestRowColor : GetRowColor(index);
            controls.Number.FontColorOverride = color;
            controls.Distance.FontColorOverride = color;
            controls.Arrow.Color = color;

            controls.Background.BackgroundColor = backgroundColor;
            if (view.Rows[index].Position is not { } position)
                continue;

            var flashStrength = _flashes.GetStrength(now, position);
            var statusColor = StatusColor(view.Rows[index].State);
            if (flashStrength > 0f)
            {
                var flashColor = KsRaidExfilGuidance.IsUsable(view.Rows[index].State) ? KsTguiPalettes.Good : KsTguiPalettes.Bad;
                controls.Background.BackgroundColor = Color.InterpolateBetween(backgroundColor, flashColor, flashStrength * FlashOpacity);

                // The status is of the flash's own colour, and would be lost on it.
                statusColor = Color.InterpolateBetween(statusColor, Color.White, flashStrength);
            }

            controls.Status.FontColorOverride = statusColor;

            controls.Arrow.Direction = KsRaidExfilGuidance.GetScreenDirection(view.ViewerPosition, position, view.EyeRotation);

            var distance = (int)MathF.Round((position - view.ViewerPosition).Length());
            if (distance == controls.ShownDistance)
                continue;

            controls.ShownDistance = distance;
            controls.Distance.Text = Loc.GetString("ks-exfil-hud-distance", ("distance", distance));
        }
    }

    private static Color StatusColor(KsRaidExfilStatus status)
    {
        return status switch
        {
            KsRaidExfilStatus.Available or KsRaidExfilStatus.Ready => KsTguiPalettes.Good,
            KsRaidExfilStatus.Conditional => KsTguiPalettes.Average,
            KsRaidExfilStatus.Closed => KsTguiPalettes.Bad,
            _ => KsTguiPalettes.TextDim,
        };
    }

    /// <summary>
    ///     The parts of a row that change while it stays the same row.
    /// </summary>
    private sealed class RowControls(StyleBoxFlat background, Label number, KsMarqueeLabel name, Label status, Label distance, KsRaidExfilArrow arrow)
    {
        public readonly StyleBoxFlat Background = background;
        public readonly Label Number = number;
        public readonly KsMarqueeLabel Name = name;
        public readonly Label Status = status;
        public readonly Label Distance = distance;
        public readonly KsRaidExfilArrow Arrow = arrow;
        public int? ShownDistance;
    }
}
