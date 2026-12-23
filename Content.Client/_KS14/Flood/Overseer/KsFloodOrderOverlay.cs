using System.Numerics;
using Content.Client._KS14.Flood.Forms;
using Content.Client._KS14.Flood.Labels;
using Content.Shared._KS14.Flood.Overseer;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Map;

namespace Content.Client._KS14.Flood.Overseer;

/// <summary>
/// Draws the overseer views and order markers for the Flood.
/// </summary>
public sealed partial class KsFloodOrderOverlay : KsFloodLabelOverlay
{
    /// <summary>
    /// Marks an overseer's view.
    /// </summary>
    public const string ViewMarker = "◊";

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodViewSystem _viewSystem = default!;

    private static readonly Vector2[] FullOutline =
    [
        new(-2, -2), new(0, -2), new(2, -2), new(-2, 0),
        new(2, 0), new(-2, 2), new(0, 2), new(2, 2),
    ];

    // Big and ringed in black, so that a mark stays legible over blood and hit flashes of its own color.
    protected override int FontSize => 26;
    protected override IReadOnlyList<Vector2> Outline => FullOutline;

    public KsFloodOrderOverlay()
    {
        // Above the growth countdowns.
        ZIndex = 1;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        Visible.Clear();
        if (args.ViewportControl == null || args.Viewport.Eye == null || args.MapId == MapId.Nullspace ||
            _playerManager.LocalEntity is not { } viewerUid || !_formSystem.CanSeeHiveInfo(viewerUid))
            return false;

        var matrix = args.ViewportControl.GetWorldToScreenMatrix();
        var viewQuery = _entityManager.EntityQueryEnumerator<KsFloodViewComponent>();
        while (viewQuery.MoveNext(out var viewUid, out _))
        {
            if (MarksView(viewUid))
                AddMarker(args, viewUid, matrix, ViewMarker, Color.LightGreen);
        }

        var orderQuery = _entityManager.EntityQueryEnumerator<KsFloodOrderMarkerComponent>();
        while (orderQuery.MoveNext(out var markerUid, out var markerComponent))
        {
            AddMarker(args, markerUid, matrix, markerComponent.Label, markerComponent.Color);
        }

        return Visible.Count > 0;
    }

    /// <summary>
    /// Whether a view is marked: scouts are not in the hive yet, and an idle view is only its overseer's body.
    /// </summary>
    public bool MarksView(EntityUid viewUid)
        => !_entityManager.HasComponent<KsFloodScoutComponent>(viewUid) && !_viewSystem.IsIdle(viewUid);

    private void AddMarker(in OverlayDrawArgs args, EntityUid uid, Matrix3x2 matrix, string label, Color color)
    {
        var point = _transformSystem.GetMapCoordinates(uid);
        if (point.MapId == args.MapId && args.WorldBounds.Contains(point.Position))
            Visible.Add((Vector2.Transform(point.Position, matrix) + new Vector2(0, 20) * UserInterfaceManager.RootControl.UIScale, label, color));
    }
}
