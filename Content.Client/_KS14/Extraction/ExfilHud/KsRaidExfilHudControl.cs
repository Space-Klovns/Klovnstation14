using System.Numerics;
using Content.Client._KS14.Lobby;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.UserInterface.Controls;
using Content.Client.Resources;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     The exfil panel, at the top of the game screen while the local player is in a raid. Folded, it is only the time to
///         the damping pulse (or its name, for a player who turned that off). Opened, by itself now and then or by a
///         click, a bar folds out of the time to the left, and then the raid's exits fold out below: each with what it
///         is and whether it works, how far and which way it is, and the nearest usable one marked; those not found or
///         closed take less room. A row flashes when its status changes. While the raid's damping override is requested or
///         active, an alert saying so is folded out below the time, open or not (<see cref="KsRaidOverrideAlert"/>). Dumb:
///         <see cref="Apply"/> is given the state every frame, and <see cref="KsRaidExfilHudFolding"/> decides when it is
///         open.
/// </summary>
public sealed partial class KsRaidExfilHudControl : BoxContainer
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;

    private static readonly Color TimerColor = Color.FromHex("#0b0d0f").WithAlpha(0.95f);
    private static readonly Color BarColor = Color.FromHex("#6c9800");
    private static readonly Color OverrideRequestedColor = Color.FromHex("#e09a1a");
    private static readonly Color OverrideActiveColor = Color.FromHex("#d8432f");
    private static readonly Color OverrideWithdrawnColor = Color.FromHex("#2b78c5");
    private static readonly Color RowColor = Color.FromHex("#15191d");
    private static readonly Color RowAlternateColor = Color.FromHex("#101316");
    private static readonly Color NearestRowColor = Color.FromHex("#26380f");
    private static readonly Color UsableColor = Color.FromHex("#9bd31c");
    private static readonly Color NumberColor = Color.FromHex("#C9D3DC");

    /// <summary>
    ///     How fast the panel unfolds, as a share of the whole a second.
    /// </summary>
    private const float UnfoldSpeed = 2.2f;

    /// <summary>
    ///     How wide the panel is when open, unless the bar's text needs more.
    /// </summary>
    private const float OpenWidth = 360f;

    /// <summary>
    ///     The space kept between the panel and what it is placed next to.
    /// </summary>
    private const float Gap = 10f;

    /// <summary>
    ///     How much of a row's own colour a flash covers at its strongest.
    /// </summary>
    private const float FlashOpacity = 0.65f;

    private const float AlertFlashOpacity = 0.85f;

    // How strong a flash has the alert's words black.
    private const float AlertDarkTextFlash = 0.3f;

    private readonly KsRaidExfilHudFolding _folding = new();
    private readonly KsRaidExfilRowFlashes _flashes = new();
    private readonly KsRaidOverrideAlert _overrideAlert = new();
    private readonly Label _timerLabel = new() { FontColorOverride = Color.White, HorizontalAlignment = HAlignment.Center };
    private readonly Label _barLabel = new() { FontColorOverride = Color.Black };
    private readonly KsRaidExfilRowBox _timerBackground = new() { BackgroundColor = TimerColor, TopRight = true };
    private readonly KsRaidExfilRowBox _barBackground = new() { BackgroundColor = BarColor, TopLeft = true };
    private readonly PanelContainer _timerBox = new();
    private readonly PanelContainer _bar = new();
    private readonly Label _alertLabel = new();
    private readonly KsTguiIcon _alertIcon = MakeIcon(KsTguiIcons.Warning);
    private readonly KsRaidExfilRowBox _alertBackdrop = new() { BackgroundColor = Color.Black.WithAlpha(0f) };
    private readonly KsRaidExfilRowBox _alertBox = new();
    private readonly PanelContainer _alert = new();
    private readonly KsFoldControl _alertFold = new() { Orientation = LayoutOrientation.Horizontal, HorizontalAlignment = HAlignment.Right };
    private readonly KsFoldControl _alertLine = new() { Orientation = LayoutOrientation.Vertical };
    private readonly PanelContainer _alertPanel = new() { Visible = false };
    private readonly BoxContainer _header = new() { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 0 };
    private readonly BoxContainer _rows = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 0 };
    private readonly KsFoldControl _barFold = new() { Orientation = LayoutOrientation.Horizontal, Visible = false };
    private readonly KsFoldControl _rowsFold = new() { Orientation = LayoutOrientation.Vertical, Visible = false };
    private readonly List<RowControls> _rowControls = new();

    private Fonts _fonts = default!;
    private bool _showTimer = true;
    private int _shownRevision = -1;
    private int? _shownTime;
    private float _openness;
    private float _openWidth = OpenWidth;
    private float _alertOpenness;
    private KsRaidOverrideAlertKind _shownAlert;

    /// <summary>
    ///     How far the bar is folded out, from 0 to 1.
    /// </summary>
    public float BarShare => _barFold.Share;

    /// <summary>
    ///     How far the exits are folded out, from 0 to 1: nothing before the bar is all the way out.
    /// </summary>
    public float RowsShare => _rowsFold.Share;

    /// <summary>
    ///     How far the damping override's alert is folded out, from 0 to 1.
    /// </summary>
    public float AlertShare => _alertPanel.Visible ? _alertFold.Share : 0f;

    public string? AlertText => _alertPanel.Visible ? _alertLabel.Text : null;

    public bool IsOpen => _folding.IsOpen(_gameTiming.RealTime);

    public KsRaidExfilHudControl()
    {
        IoCManager.InjectDependencies(this);

        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 0;
        MouseFilter = MouseFilterMode.Stop;
        HorizontalAlignment = HAlignment.Right;
        VerticalAlignment = VAlignment.Top;

        // Held by its top right corner: whatever it grows to, it grows away from what is right of it.
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.TopRight);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Begin);
        Visible = false;

        _timerBox.PanelOverride = _timerBackground;
        _bar.PanelOverride = _barBackground;
        _bar.AddChild(MakeBarContents(MakeIcon(KsTguiIcons.RightFromBracket), _barLabel));
        _barFold.AddChild(_bar);

        _timerLabel.Margin = new Thickness(10, 5, 10, 5);
        _timerBox.HorizontalExpand = true;
        _timerBox.AddChild(_timerLabel);

        _header.AddChild(_barFold);
        _header.AddChild(_timerBox);
        AddChild(_header);

        _alert.PanelOverride = _alertBox;
        _alert.AddChild(MakeBarContents(_alertIcon, _alertLabel));
        _alertFold.AddChild(_alert);
        _alertLine.AddChild(_alertFold);

        // Around what clips, or the pixel its box is drawn past the line would be clipped too.
        _alertPanel.PanelOverride = _alertBackdrop;
        _alertPanel.AddChild(_alertLine);
        AddChild(_alertPanel);

        _rowsFold.AddChild(_rows);
        AddChild(_rowsFold);
    }

    /// <summary>
    ///     A bar's icon, all of them as wide, so that the words after them line up.
    /// </summary>
    private static KsTguiIcon MakeIcon(string glyph)
    {
        return new KsTguiIcon
        {
            Glyph = glyph,
            IconSize = 1.85f,
            IconColor = Color.Black,
            Align = Label.AlignMode.Center,
            MinWidth = 22f,
            VerticalAlignment = VAlignment.Center,
        };
    }

    private static BoxContainer MakeBarContents(Control icon, Label label)
    {
        return new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 8,
            Margin = new Thickness(7, 5, 10, 5),
            Children = { icon, label },
        };
    }

    // The configuration manager outlives the game screen, so the subscription lasts only while this is on it.
    protected override void EnteredTree()
    {
        base.EnteredTree();
        _configurationManager.OnValueChanged(KsCCVars.LobbyFont, OnFontChanged, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.ExtractionHudPulseTimer, OnTimerSettingChanged, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.ClientLocale, OnLocaleChanged, invokeImmediately: true);
    }

    protected override void ExitedTree()
    {
        _configurationManager.UnsubValueChanged(KsCCVars.LobbyFont, OnFontChanged);
        _configurationManager.UnsubValueChanged(KsCCVars.ExtractionHudPulseTimer, OnTimerSettingChanged);
        _configurationManager.UnsubValueChanged(KsCCVars.ClientLocale, OnLocaleChanged);
        base.ExitedTree();
    }

    private void OnTimerSettingChanged(bool shown)
    {
        _showTimer = shown;
        _timerBox.MinWidth = 0f;
    }

    /// <summary>
    ///     Says everything again, in the new language.
    /// </summary>
    private void OnLocaleChanged(string locale)
    {
        ToolTip = Loc.GetString("ks-exfil-hud-tooltip");
        _barLabel.Text = Loc.GetString("ks-exfil-hud-header");
        UpdateAlertText();
        _shownTime = null;
        _timerBox.MinWidth = 0f;
        _shownRevision = -1;
    }

    /// <summary>
    ///     The panel is in the lobby's font.
    /// </summary>
    private void OnFontChanged(string fontId)
    {
        var family = KsLobbySheetlet.ResolveFontFamily(fontId);
        _fonts = new Fonts(
            _resourceCache.GetFont(family.Bold, 15),
            _resourceCache.GetFont(family.Regular, 13),
            _resourceCache.GetFont(family.Bold, 13),
            _resourceCache.GetFont(family.Regular, 13),
            _resourceCache.GetFont(family.Bold, 11));
        _timerLabel.FontOverride = _fonts.Timer;
        _barLabel.FontOverride = _fonts.Bar;
        _alertLabel.FontOverride = _fonts.Number;

        // The width the time has kept was the old font's, and the rows are made again in the new one.
        _timerBox.MinWidth = 0f;
        _shownRevision = -1;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        Toggle();
        args.Handle();
    }

    /// <summary>
    ///     What a click does: opens it until the next, or folds it.
    /// </summary>
    public void Toggle()
    {
        _folding.Toggle(_gameTiming.RealTime);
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
            _barFold.Visible = false;
            _rowsFold.Visible = false;
            _alertOpenness = 0f;
            _overrideAlert.Clear();
            _alertPanel.Visible = false;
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

        // As wide as it has been: the time mustn't change width with its digits.
        _timerBox.Measure(Vector2Helpers.Infinity);
        SetMinWidth(_timerBox, MathF.Max(_timerBox.MinWidth, _timerBox.DesiredSize.X));

        var step = UnfoldSpeed * frameTime;
        UpdateAlert(shown, now, step);

        // All the lines of the open panel are as wide as the widest needs.
        var alertWidth = _shownAlert == KsRaidOverrideAlertKind.None ? 0f : GetContentsWidth(_alert);
        _openWidth = MathF.Max(MathF.Max(OpenWidth, alertWidth), GetContentsWidth(_bar) + _timerBox.MinWidth);
        SetMinWidth(_bar, _openWidth - _timerBox.MinWidth);

        var target = _folding.IsOpen(now) ? 1f : 0f;
        _openness = Math.Clamp(target, _openness - step, _openness + step);

        // The first half is the bar's, the second the rows'.
        _barFold.Share = Ease(_openness * 2f);
        _rowsFold.Share = Ease(_openness * 2f - 1f);
        _barFold.Visible = _barFold.Share > 0f;

        // As wide as it needs, or as the line above it has come to be.
        SetMinWidth(_alert, MathF.Max(alertWidth, _timerBox.MinWidth + _bar.MinWidth * _barFold.Share));

        var wasShown = _rowsFold.Visible;
        _rowsFold.Visible = _rowsFold.Share > 0f;

        // Rows already out don't have a hole above them while the alert unfolds.
        _alertBackdrop.BackgroundColor = _rowsFold.Visible ? RowAlternateColor : Color.Black.WithAlpha(0f);

        // Folded, the time keeps its own width above an alert that is wider.
        var headerAlignment = _rowsFold.Visible ? HAlignment.Stretch : HAlignment.Right;
        if (_header.HorizontalAlignment != headerAlignment)
            _header.HorizontalAlignment = headerAlignment;

        UpdateCorners();
        if (!_rowsFold.Visible)
            return;

        // An opening panel shows every name from its start.
        if (!wasShown)
        {
            foreach (var row in _rowControls)
                row.Name.Restart();
        }

        UpdateRows(shown, now);
    }

    /// <summary>
    ///     Puts the panel's top right corner left of <paramref name="leftOf"/> (or at the right edge of its parent, for
    ///         null), level with the top of <paramref name="levelWith"/>. Where there is no room beside
    ///         <paramref name="clearOf"/>, which has the left of the screen, for all of it opened, it goes below that
    ///         instead, folded or not, so it doesn't jump as it opens; and likewise for <paramref name="clearOfNext"/>, which is lower. Called every frame, as any of them may move without
    ///         an event to say so; does nothing while they stay put.
    /// </summary>
    public void Place(Control? leftOf, Control levelWith, Control? clearOf, Control? clearOfNext = null)
    {
        if (Parent is not { } parent)
            return;

        var origin = parent.GlobalPosition;
        var right = (leftOf == null ? parent.Size.X : leftOf.GlobalPosition.X - origin.X) - Gap;
        var top = levelWith.GlobalPosition.Y - origin.Y;

        top = GetTopClearOf(clearOf, origin, right, top);
        top = GetTopClearOf(clearOfNext, origin, right, top);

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

    private float GetTopClearOf(Control? obstacle, Vector2 origin, float right, float top)
    {
        if (obstacle is not { VisibleInTree: true, Size: { X: > 0f, Y: > 0f } })
            return top;

        var end = obstacle.GlobalPosition + obstacle.Size - origin;
        return right - _openWidth < end.X + Gap && top < end.Y + Gap ? end.Y + Gap : top;
    }

    /// <summary>
    ///     Only when it differs: setting it lays the control out again even to what it was, and this is asked every frame.
    /// </summary>
    private static void SetMinWidth(Control control, float width)
    {
        if (control.MinWidth != width)
            control.MinWidth = width;
    }

    private static float Ease(float progress)
    {
        progress = Math.Clamp(progress, 0f, 1f);
        return progress * progress * (3f - 2f * progress);
    }

    private static float GetContentsWidth(PanelContainer bar)
    {
        var contents = bar.GetChild(0);
        contents.Measure(Vector2Helpers.Infinity);
        return contents.DesiredSize.X;
    }

    /// <summary>
    ///     Folds the alert out or away, and shows what it says and its flash (<see cref="KsRaidOverrideAlert"/>).
    /// </summary>
    private void UpdateAlert(KsRaidExfilHudView view, TimeSpan now, float step)
    {
        _overrideAlert.Update(now, view.MapUid, view.OverrideStage, view.Purging);
        if (_shownAlert != _overrideAlert.Kind)
        {
            _shownAlert = _overrideAlert.Kind;
            _alertIcon.Glyph = _shownAlert == KsRaidOverrideAlertKind.Withdrawn ? KsTguiIcons.Check : KsTguiIcons.Warning;
            UpdateAlertText();
        }

        var (backgroundColor, textColor) = _shownAlert switch
        {
            KsRaidOverrideAlertKind.Active => (OverrideActiveColor, Color.White),
            KsRaidOverrideAlertKind.Withdrawn => (OverrideWithdrawnColor, Color.White),
            _ => (OverrideRequestedColor, Color.Black),
        };

        // It flashes white, on which white words would be lost. They turn black at once, as between the two they'd be lost too.
        var flashStrength = _overrideAlert.GetFlashStrength(now);
        _alertBox.BackgroundColor = Color.InterpolateBetween(backgroundColor, Color.White, flashStrength * AlertFlashOpacity);
        if (flashStrength > AlertDarkTextFlash)
            textColor = Color.Black;

        _alertIcon.IconColor = textColor;
        _alertLabel.FontColorOverride = textColor;

        // Twice the panel's speed, which is that of its bar alone.
        var target = _overrideAlert.IsOut ? 1f : 0f;
        _alertOpenness = Math.Clamp(target, _alertOpenness - step * 2f, _alertOpenness + step * 2f);

        // The line makes its room in the first quarter, so rows below it slide rather than jump.
        _alertFold.Share = Ease(_alertOpenness);
        _alertLine.Share = Ease(_alertOpenness * 4f);
        _alertPanel.Visible = _alertOpenness > 0f;
    }

    private void UpdateAlertText()
    {
        _alertLabel.Text = _shownAlert switch
        {
            KsRaidOverrideAlertKind.Requested => Loc.GetString("ks-exfil-hud-override-requested"),
            KsRaidOverrideAlertKind.Active => Loc.GetString("ks-exfil-hud-override-active"),
            KsRaidOverrideAlertKind.Withdrawn => Loc.GetString("ks-exfil-hud-override-withdrawn"),
            _ => null,
        };
    }

    /// <summary>
    ///     Rounds the corners that are the outline's, whatever is folded out: a line's own are square where another
    ///         line, or the rest of its own, meets them.
    /// </summary>
    private void UpdateCorners()
    {
        var isBarShown = _barFold.Visible;
        var isLast = !_alertPanel.Visible && !_rowsFold.Visible;
        _barBackground.BottomLeft = isLast;
        _timerBackground.TopLeft = !isBarShown;
        _timerBackground.BottomLeft = isLast && !isBarShown;
        _timerBackground.BottomRight = isLast;

        // It sticks out left of the line above it while that is the shorter.
        _alertBox.TopLeft = _alert.MinWidth > _timerBox.MinWidth + _bar.MinWidth * _barFold.Share;
        _alertBox.BottomLeft = !_rowsFold.Visible;
        _alertBox.BottomRight = !_rowsFold.Visible;
    }

    /// <summary>
    ///     Not the empty corner beside the time, which a wider alert below it leaves: clicks there are the game's.
    /// </summary>
    protected override bool HasPoint(Vector2 point)
    {
        return base.HasPoint(point) && (point.Y >= _header.Size.Y || point.X >= _header.Position.X);
    }

    private void UpdateTimer(KsRaidExfilHudView view)
    {
        // The text is made again only when it changes, as a label is laid out again whenever it is given one.
        const int purging = -1;
        const int noTimer = -2;

        var time = noTimer;
        if (_showTimer && view.Purging)
            time = purging;
        else if (_showTimer && view.PulseRemaining is { } remaining)
            time = Math.Max((int)Math.Ceiling(remaining.TotalSeconds), 0);

        if (_shownTime == time)
            return;

        _shownTime = time;
        if (time == purging)
        {
            _timerLabel.Text = Loc.GetString("ks-exfil-hud-purging");
            _timerLabel.FontColorOverride = KsTguiPalettes.Bad;
            return;
        }

        if (time == noTimer)
        {
            _timerLabel.Text = Loc.GetString("ks-exfil-hud-tab");
            _timerLabel.FontColorOverride = Color.White;
            return;
        }

        var (minutes, seconds) = KsRaidTime.SplitTime(TimeSpan.FromSeconds(time));
        _timerLabel.Text = Loc.GetString("ks-exfil-hud-pulse", ("time", $"{minutes:D2}:{seconds:D2}"));
        _timerLabel.FontColorOverride = time < 60 ? KsTguiPalettes.Bad : Color.White;
    }

    private void Populate(IReadOnlyList<KsRaidExfilRow> rows)
    {
        _rows.RemoveAllChildren();
        _rowControls.Clear();
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var isUnavailable = row.State is KsRaidExfilStatus.Unknown or KsRaidExfilStatus.Closed;
            var number = new Label
            {
                Text = Loc.GetString("ks-exfil-hud-exit", ("number", row.Number)),
                FontOverride = _fonts.Number,
            };

            // The name has what room the number leaves, and scrolls where that is too little.
            var name = new KsMarqueeLabel { HorizontalExpand = true, VerticalAlignment = VAlignment.Center };
            name.Label.Text = row.Name;
            name.Label.FontOverride = _fonts.Name;
            name.Label.FontColorOverride = isUnavailable ? KsTguiPalettes.TextDim : Color.White;

            var status = new Label { Text = row.Status, FontOverride = _fonts.Status };
            var distance = new Label { FontOverride = _fonts.Number };
            var arrow = new KsRaidExfilArrow();

            var text = new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                SeparationOverride = 1,
                HorizontalExpand = true,
                VerticalAlignment = VAlignment.Center,
                Margin = new Thickness(9, isUnavailable ? 3 : 5, 8, isUnavailable ? 3 : 5),
                Children =
                {
                    new BoxContainer
                    {
                        Orientation = LayoutOrientation.Horizontal,
                        SeparationOverride = 8,
                        Children = { number, name },
                    },
                },
            };

            // Below the time: the way to an exit, or, for one there is no use going to, only that.
            var side = new BoxContainer
            {
                Orientation = LayoutOrientation.Horizontal,
                SeparationOverride = 8,
                HorizontalAlignment = HAlignment.Center,
                VerticalAlignment = VAlignment.Center,
            };
            if (isUnavailable)
            {
                side.AddChild(status);
            }
            else
            {
                text.AddChild(status);
                side.AddChild(distance);
                side.AddChild(arrow);
            }

            var sideCell = new Control { MinWidth = _timerBox.MinWidth, Children = { side } };
            var isLast = index == rows.Count - 1;
            var background = new KsRaidExfilRowBox { BackgroundColor = GetRowColor(index), BottomLeft = isLast, BottomRight = isLast };
            _rows.AddChild(new PanelContainer
            {
                PanelOverride = background,
                Children =
                {
                    new BoxContainer
                    {
                        Orientation = LayoutOrientation.Horizontal,
                        SeparationOverride = 0,
                        Children = { text, sideCell },
                    },
                },
            });
            _rowControls.Add(new RowControls(background, number, name, status, distance, arrow, sideCell));
        }

        // Digits differ in width, and the names start in line whatever the number.
        var numberWidth = 0f;
        foreach (var row in _rowControls)
        {
            row.Number.Measure(Vector2Helpers.Infinity);
            numberWidth = MathF.Max(numberWidth, row.Number.DesiredSize.X);
        }

        foreach (var row in _rowControls)
            row.Number.MinWidth = numberWidth;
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
            var color = isNearest ? UsableColor : NumberColor;
            var backgroundColor = isNearest ? NearestRowColor : GetRowColor(index);
            controls.Number.FontColorOverride = StatusNumberColor(view.Rows[index].State);
            SetMinWidth(controls.SideCell, _timerBox.MinWidth);
            controls.Distance.FontColorOverride = color;
            controls.Arrow.Color = color;

            var statusColor = StatusColor(view.Rows[index].State);
            controls.Background.BackgroundColor = backgroundColor;
            controls.Status.FontColorOverride = statusColor;
            if (view.Rows[index].Position is not { } position)
                continue;

            var flashStrength = _flashes.GetStrength(now, position);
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

    private static Color StatusNumberColor(KsRaidExfilStatus status)
    {
        if (KsRaidExfilGuidance.IsUsable(status))
            return UsableColor;

        return status == KsRaidExfilStatus.Conditional ? NumberColor : KsTguiPalettes.TextDim;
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
    private sealed class RowControls(KsRaidExfilRowBox background, Label number, KsMarqueeLabel name, Label status, Label distance, KsRaidExfilArrow arrow, Control sideCell)
    {
        public readonly KsRaidExfilRowBox Background = background;
        public readonly Label Number = number;
        public readonly KsMarqueeLabel Name = name;
        public readonly Label Status = status;
        public readonly Label Distance = distance;
        public readonly KsRaidExfilArrow Arrow = arrow;
        public readonly Control SideCell = sideCell;
        public int? ShownDistance;
    }

    private sealed record Fonts(Font Timer, Font Bar, Font Number, Font Name, Font Status);
}
