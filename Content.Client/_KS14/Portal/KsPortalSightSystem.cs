using System.Numerics;
using Content.Shared._KS14.Occlusion;
using Robust.Shared.Map;

namespace Content.Client._KS14.Portal;

/// <summary>
///     Finds where sight starts on the far side of a view portal (<see cref="KsPortalSight"/>) among the walls there.
/// </summary>
public sealed partial class KsPortalSightSystem : EntitySystem
{
    /// <summary>
    ///     How far past an occluder's bounds a hit may lie and still be believed. Far above float error.
    /// </summary>
    private const float HitSlack = 0.01f;

    [Dependency] private OccluderSystem _occluderSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <inheritdoc cref="KsPortalSight.FindOrigin{TState}"/>
    public Vector2? FindOrigin(MapId mapId, Vector2 viewer, Vector2 doorwayStart, Vector2 doorwayEnd)
    {
        return KsPortalSight.FindOrigin(
            viewer,
            doorwayStart,
            doorwayEnd,
            (System: this, MapId: mapId),
            static (from, to, state) => state.System.IsClear(state.MapId, from, to));
    }

    /// <remarks>
    ///     Not the examine system's check, which overlooks an occluder that either point is inside of: an eye inside a wall
    ///         sees nothing.
    /// </remarks>
    private bool IsClear(MapId mapId, Vector2 from, Vector2 to)
    {
        // The engine calls a ray without length clear wherever it is.
        if (from == to)
            return !IsInsideOccluder(mapId, to);

        return _occluderSystem.InRangeUnoccluded(
            new MapCoordinates(from, mapId),
            new MapCoordinates(to, mapId),
            range: 0f,
            (TransformSystem: _transformSystem, From: from, To: to),
            static (occluder, state) =>
            {
                // A ray along a tile edge is reported as hitting every occluder on that line (see KsSegmentBounds).
                var (position, rotation) = state.TransformSystem.GetWorldPositionRotation(occluder.Comp2);
                var bounds = new Box2Rotated(occluder.Comp1.LocalBounds.Translated(position), rotation, position)
                    .CalcBoundingBox()
                    .Enlarged(HitSlack);

                return !KsSegmentBounds.Touches(state.From, state.To, bounds);
            });
    }

    private bool IsInsideOccluder(MapId mapId, Vector2 point)
    {
        var occluders = new HashSet<Entity<OccluderComponent, TransformComponent>>();
        _occluderSystem.QueryAabb(occluders, mapId, Box2.CenteredAround(point, new Vector2(HitSlack)));

        foreach (var occluder in occluders)
        {
            if (_occluderSystem.ContainsPoint(occluder.Comp1, occluder.Comp2, point))
                return true;
        }

        return false;
    }
}
