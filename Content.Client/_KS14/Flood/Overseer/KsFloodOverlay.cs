using System.Numerics;
using Content.Client._KS14.Flood.Biomass;
using Content.Client._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Overseer;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Flood.Overseer;

/// <summary>
/// Draws growth countdowns, and for Flood viewers the overseer views and order markers.
/// The countdown follows the server deadline, so it needs no per-second network updates.
/// </summary>
public sealed partial class KsFloodOverlay : Overlay
{
    /// <summary>
    /// Marks an overseer's view.
    /// </summary>
    public const string ViewMarker = "◊";

    /// <summary>
    /// Marks a rally order.
    /// </summary>
    public const string RallyMarker = "○";

    /// <summary>
    /// Marks an attack order.
    /// </summary>
    public const string AttackMarker = "×";

    /// <summary>
    /// Shown while a countdown is held.
    /// </summary>
    public const string HeldTimer = "II";

    /// <summary>
    /// Font the markers and timers are drawn with.
    /// </summary>
    public static readonly ResPath FontPath = new("/Fonts/NotoSans/NotoSans-Regular.ttf");

    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private KsFloodGrowthSystem _growthSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private IResourceCache _resources = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    private readonly List<(Vector2 Position, string Label, Color Color)> _visible = [];
    private readonly Dictionary<int, string> _labels = new();
    private Font? _font;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _visible.Clear();
        if (args.ViewportControl == null || args.Viewport.Eye == null || args.MapId == MapId.Nullspace ||
            _players.LocalEntity is not { } viewer || !_formSystem.CanSeeHiveInfo(viewer))
            return false;

        var matrix = args.ViewportControl.GetWorldToScreenMatrix();
        var query = _entities.EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (query.MoveNext(out var uid, out var growth))
        {
            // A predicted placement has no server deadline yet.
            if (growth.NextSpawn == TimeSpan.Zero)
                continue;

            var point = _transform.GetMapCoordinates(uid);
            if (point.MapId != args.MapId || !args.WorldBounds.Contains(point.Position))
                continue;

            var position = Vector2.Transform(point.Position, matrix);
            if (growth.Hold != KsFloodSpawnHold.None)
            {
                _visible.Add((position, HeldTimer, Color.Orange));
                continue;
            }

            var seconds = _growthSystem.GetSecondsLeft((uid, growth));
            if (!_labels.TryGetValue(seconds, out var label))
                _labels[seconds] = label = seconds.ToString();

            _visible.Add((position, label, growth.Warned ? Color.Yellow : Color.LightGreen));
        }

        if (_entities.HasComponent<KsFloodFormComponent>(viewer))
        {
            var eyes = _entities.EntityQueryEnumerator<KsFloodViewComponent>();
            while (eyes.MoveNext(out var eye, out var view))
            {
                if (!view.Scouting)
                    AddMarker(args, eye, matrix, ViewMarker, Color.LightGreen);
            }

            var orders = _entities.EntityQueryEnumerator<KsFloodOrderMarkerComponent>();
            while (orders.MoveNext(out var marker, out var order))
                AddMarker(args, marker, matrix, order.Attack ? AttackMarker : RallyMarker, order.Attack ? Color.Red : Color.Yellow);
        }

        return _visible.Count > 0;
    }

    private void AddMarker(in OverlayDrawArgs args, EntityUid uid, Matrix3x2 matrix, string label, Color color)
    {
        var point = _transform.GetMapCoordinates(uid);
        if (point.MapId == args.MapId && args.WorldBounds.Contains(point.Position))
            _visible.Add((Vector2.Transform(point.Position, matrix) + new Vector2(0, 20) * _userInterfaceManager.RootControl.UIScale, label, color));
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        _font ??= new VectorFont(_resources.GetResource<FontResource>(FontPath), 11);
        var handle = args.ScreenHandle;
        var uiScale = _userInterfaceManager.RootControl.UIScale;
        foreach (var (position, label, color) in _visible)
        {
            var size = handle.GetDimensions(_font, label, uiScale);
            var start = position - new Vector2(size.X / 2f, size.Y + 14f * uiScale);
            handle.DrawString(_font, start + Vector2.One * uiScale, label, uiScale, Color.Black);
            handle.DrawString(_font, start, label, uiScale, color);
        }
    }
}
