using System.Numerics;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.ClownCar;

public sealed partial class KsClownCarSystem
{
    [Dependency] private AnchorableSystem _anchorableSystem = default!;

    private const float MaxEjectAngleStepDegrees = 5f;
    private const float MinEjectPointSeparationSq = 0.000001f;

    /// <summary>
    ///     Deterministic balanced landing points for ejecting <paramref name="count"/> occupants: each near its ideal
    ///         ring angle, skipping wall-blocked and duplicate points, falling back to the car's map coordinates.
    /// </summary>
    private List<MapCoordinates> GetEjectPositions(Entity<KsClownCarComponent> car, int count)
    {
        var positions = new List<MapCoordinates>(count);
        if (count <= 0)
            return positions;

        var mapId = Transform(car.Owner).MapID;
        var origin = _transformSystem.GetWorldPosition(car.Owner);
        var fallback = _transformSystem.GetMapCoordinates(car.Owner);
        var stepDegrees = MathF.Max(MathF.Min(360f / count / 4f, MaxEjectAngleStepDegrees), 0.05f);
        var maxOffsetSteps = (int) MathF.Ceiling(180f / stepDegrees);
        var used = new List<Vector2>(count);
        var tileCache = new Dictionary<Vector2i, bool>();

        for (var index = 0; index < count; index++)
        {
            var idealDegrees = 360f * index / count;
            if (!TryFindEjectPoint(car, origin, mapId, idealDegrees, stepDegrees, maxOffsetSteps,
                    used, tileCache, out var point))
            {
                positions.Add(fallback);
                continue;
            }

            used.Add(point.Position);
            positions.Add(point);
        }

        return positions;
    }

    private bool TryFindEjectPoint(Entity<KsClownCarComponent> car,
        Vector2 origin,
        MapId mapId,
        float idealDegrees,
        float stepDegrees,
        int maxOffsetSteps,
        List<Vector2> used,
        Dictionary<Vector2i, bool> tileCache,
        out MapCoordinates point)
    {
        for (var offsetIndex = 0; offsetIndex <= maxOffsetSteps * 2; offsetIndex++)
        {
            var offsetSteps = offsetIndex == 0
                ? 0
                : (offsetIndex + 1) / 2 * (offsetIndex % 2 == 1 ? 1 : -1);
            var angle = Angle.FromDegrees(idealDegrees + offsetSteps * stepDegrees);
            var candidate = origin + car.Comp.EjectRadius * angle.ToVec();
            if (IsUsedEjectPoint(candidate, used))
                continue;

            var coordinates = new MapCoordinates(candidate, mapId);
            if (IsBlockedForMobs(coordinates, tileCache))
                continue;

            point = coordinates;
            return true;
        }

        point = default;
        return false;
    }

    private static bool IsUsedEjectPoint(Vector2 candidate, List<Vector2> used)
    {
        foreach (var point in used)
        {
            if ((candidate - point).LengthSquared() < MinEjectPointSeparationSq)
                return true;
        }

        return false;
    }

    private bool IsBlockedForMobs(MapCoordinates position, Dictionary<Vector2i, bool> tileCache)
    {
        if (!_mapSystem.TryFindGridAt(position, out var gridUid, out var grid))
            return false;

        var indices = _mapSystem.TileIndicesFor(gridUid, grid, position);
        if (tileCache.TryGetValue(indices, out var blocked))
            return blocked;

        blocked = !_anchorableSystem.TileFree((gridUid, grid), indices,
            (int) CollisionGroup.MobLayer, (int) CollisionGroup.MobMask);
        tileCache[indices] = blocked;
        return blocked;
    }
}
