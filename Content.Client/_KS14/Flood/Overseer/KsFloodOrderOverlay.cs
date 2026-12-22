using System.Numerics;
using Content.Client._KS14.Flood.Labels;
using Content.Shared._KS14.Flood.Forms;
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

    /// <summary>
    /// Marks a rally order.
    /// </summary>
    public const string RallyMarker = "○";

    /// <summary>
    /// Marks an attack order.
    /// </summary>
    public const string AttackMarker = "×";

    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    public KsFloodOrderOverlay()
    {
        // Above the growth countdowns.
        ZIndex = 1;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        Visible.Clear();
        if (args.ViewportControl == null || args.Viewport.Eye == null || args.MapId == MapId.Nullspace ||
            _playerManager.LocalEntity is not { } viewerUid ||
            !_entityManager.HasComponent<KsFloodFormComponent>(viewerUid))
            return false;

        var matrix = args.ViewportControl.GetWorldToScreenMatrix();
        var viewQuery = _entityManager.EntityQueryEnumerator<KsFloodViewComponent>();
        while (viewQuery.MoveNext(out var viewUid, out _))
        {
            if (!_entityManager.HasComponent<KsFloodScoutComponent>(viewUid))
                AddMarker(args, viewUid, matrix, ViewMarker, Color.LightGreen);
        }

        var orderQuery = _entityManager.EntityQueryEnumerator<KsFloodOrderMarkerComponent>();
        while (orderQuery.MoveNext(out var markerUid, out var markerComponent))
        {
            AddMarker(args, markerUid, matrix, markerComponent.Attack ? AttackMarker : RallyMarker,
                markerComponent.Attack ? Color.Red : Color.Yellow);
        }

        return Visible.Count > 0;
    }

    private void AddMarker(in OverlayDrawArgs args, EntityUid uid, Matrix3x2 matrix, string label, Color color)
    {
        var point = _transformSystem.GetMapCoordinates(uid);
        if (point.MapId == args.MapId && args.WorldBounds.Contains(point.Position))
            Visible.Add((Vector2.Transform(point.Position, matrix) + new Vector2(0, 20) * UserInterfaceManager.RootControl.UIScale, label, color));
    }
}
