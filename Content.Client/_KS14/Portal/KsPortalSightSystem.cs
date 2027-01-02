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

    private static readonly Vector2[] Around =
    [
        new(1f, 0f), new(0.7071f, 0.7071f), new(0f, 1f), new(-0.7071f, 0.7071f),
        new(-1f, 0f), new(-0.7071f, -0.7071f), new(0f, -1f), new(0.7071f, -0.7071f),
    ];

    [Dependency] private OccluderSystem _occluderSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>Scratch space of <see cref="IsOpen"/>, which only the render thread calls.</summary>
    private readonly HashSet<Entity<OccluderComponent, TransformComponent>> _nearbyOccluders = [];

    /// <inheritdoc cref="KsPortalSight.FindOrigin{TState}"/>
    public Vector2? FindOrigin(MapId mapId, Vector2 viewer, Vector2 doorwayStart, Vector2 doorwayEnd)
    {
        return KsPortalSight.FindOrigin(
            viewer,
            doorwayStart,
            doorwayEnd,
            (System: this, MapId: mapId),
            static (from, to, state) => state.System.IsClear(state.MapId, from, to),
            static (point, margin, state) => state.System.IsOpen(state.MapId, point, margin));
    }

    /// <remarks>
    ///     Not the examine system's check, which overlooks an occluder that either point is inside of: an eye inside a wall
    ///         sees nothing.
    /// </remarks>
    private bool IsClear(MapId mapId, Vector2 from, Vector2 to)
    {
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

    /// <summary>
    ///     Whether a point is outside of every occluder, and none reaches within a distance of it. Tried at the point and at
    ///         eight spots around it, so a corner may poke in between two of those, by no more than half the distance.
    /// </summary>
    private bool IsOpen(MapId mapId, Vector2 point, float margin)
    {
        _nearbyOccluders.Clear();
        _occluderSystem.QueryAabb(_nearbyOccluders, mapId, Box2.CenteredAround(point, new Vector2(margin * 2f)));

        foreach (var (_, occluderComponent, transformComponent) in _nearbyOccluders)
        {
            if (_occluderSystem.ContainsPoint(occluderComponent, transformComponent, point))
                return false;

            foreach (var direction in Around)
            {
                if (_occluderSystem.ContainsPoint(occluderComponent, transformComponent, point + direction * margin))
                    return false;
            }
        }

        return true;
    }
}
