using Content.Server._KS14.NPC.LineOfFire;
using Content.Shared.Physics;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Fight;

/// <summary>
///     Where a squad member sent somewhere in a fight can stand, and how far it is from there: shared by the push
///         (<see cref="NpcSquadPushSystem"/>) and the flank
///         (<see cref="NpcSquadFlankSystem"/>).
/// </summary>
public sealed partial class NpcStandSpotSystem : EntitySystem
{
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     Somewhere to stand <paramref name="distance"/> tiles from the hostile, about <paramref name="bearing"/> round it,
    ///         with a shot at it for a gun that stops at <paramref name="shotMask"/>: turned a little, or further out, if that
    ///         is a wall.
    /// </summary>
    public bool TryFindStandSpot(CollisionGroup shotMask,
        MapCoordinates hostileCoordinates,
        Angle bearing,
        float distance,
        Angle[] turns,
        out EntityCoordinates spot)
    {
        spot = default;

        for (var further = 0; further < 3; further++)
        {
            foreach (var turn in turns)
            {
                var direction = (bearing + turn).ToVec();
                var point = new MapCoordinates(hostileCoordinates.Position + direction * (distance + further), hostileCoordinates.MapId);

                if (IsStandSpot(shotMask, hostileCoordinates, point, out spot))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="point"/> is floor, with a clear shot from there at the hostile for a gun that stops at
    ///         <paramref name="shotMask"/>, and where that is on its grid. The shot is looked at from the hostile's end: a ray
    ///         from inside a wall does not see the wall it starts in, so a spot in one would pass.
    /// </summary>
    public bool IsStandSpot(CollisionGroup shotMask, MapCoordinates hostileCoordinates, MapCoordinates point, out EntityCoordinates spot)
    {
        spot = default;

        if (!_mapSystem.TryFindGridAt(point, out var gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, point);
        if (!_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            !_npcLineOfFireSystem.IsClear(hostileCoordinates, point, shotMask))
            return false;

        spot = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        return true;
    }

    public float GetDistance(EntityUid uid, EntityCoordinates coordinates)
    {
        return Transform(uid).Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance)
            ? distance
            : float.MaxValue;
    }
}
