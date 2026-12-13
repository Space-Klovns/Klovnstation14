using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.NPC.HTN;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using System.Numerics;

namespace Content.Server._KS14.Extraction.Admin;

/// <summary>
///     Where the admin console commands may teleport someone in a raid.
/// </summary>
public enum KsRaidTeleportTarget : byte
{
    Insertion,
    Connector,
    Plant,
    Beacon,
}

/// <summary>
///     What the admin commands ask of the current raid: the raid itself, a summary of it, and the places a caller can
///         be sent to. What changes the raid (ending it, the clock, the power) is the systems' own and is called
///         from the commands directly.
/// </summary>
public sealed partial class KsRaidAdminSystem : EntitySystem
{
    /// <summary>
    ///     How far from a wanted tile, in tiles, to look for one nothing stands on.
    /// </summary>
    private const int OpenTileSearchRadius = 3;

    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidPowerSystem _powerSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     The round's rule and the raid map it has now: open, or being purged.
    /// </summary>
    public bool TryGetRaid(out Entity<KsExtractionRuleComponent> rule, out Entity<KsRaidMapComponent> raidMap)
    {
        raidMap = default;

        if (!_ruleSystem.TryGetActiveRule(out rule)
            || rule.Comp.RaidMapUid is not { } mapUid
            || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent))
            return false;

        raidMap = (mapUid, raidMapComponent);
        return true;
    }

    /// <summary>
    ///     How many reachable rooms each zone of the raid map holds, by zone index.
    /// </summary>
    public int[] CountRoomsPerZone(KsRaidMapComponent raidMap, int zoneCount)
    {
        var counts = new int[Math.Max(zoneCount, 1)];
        foreach (var room in raidMap.Rooms)
        {
            if (room.Zone >= 0 && room.Zone < counts.Length)
                counts[room.Zone]++;
        }

        return counts;
    }

    /// <summary>
    ///     The NPCs on the raid map, counted by the prototype they were made from.
    /// </summary>
    public Dictionary<EntProtoId, int> CountNpcs(EntityUid raidMapUid)
    {
        var counts = new Dictionary<EntProtoId, int>();
        var query = AllEntityQuery<HTNComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent, out var metaDataComponent))
        {
            if (transformComponent.MapUid != raidMapUid || metaDataComponent.EntityPrototype is not { } prototype)
                continue;

            counts[prototype.ID] = counts.GetValueOrDefault(prototype.ID) + 1;
        }

        return counts;
    }

    /// <summary>
    ///     Whether the raid's facility has power now; null on a raid map with no plant.
    /// </summary>
    public bool? GetPower(EntityUid raidMapUid)
    {
        return _raidPowerQuery.HasComp(raidMapUid) ? _powerSystem.IsPowered(raidMapUid) : null;
    }

    /// <summary>
    ///     Where <paramref name="target"/> is, as a tile to stand on beside it. <paramref name="index"/> picks among
    ///         insertions and connectors, in the order the map lists them; the plant and the nearest beacon (to
    ///         <paramref name="callerUid"/>, or the first where it is not on the raid map) have one each.
    /// </summary>
    public bool TryGetTeleportDestination(
        Entity<KsRaidMapComponent> raidMap,
        KsRaidTeleportTarget target,
        int index,
        EntityUid callerUid,
        out EntityCoordinates coordinates)
    {
        coordinates = default;

        if (!_gridQuery.TryComp(raidMap.Comp.GridUid, out var gridComponent))
            return false;

        Vector2i aim;
        switch (target)
        {
            case KsRaidTeleportTarget.Insertion:
                if (index < 0 || index >= raidMap.Comp.InsertionTiles.Count)
                    return false;

                aim = raidMap.Comp.InsertionTiles[index];
                break;
            case KsRaidTeleportTarget.Connector:
                if (index < 0 || index >= raidMap.Comp.Connectors.Count)
                    return false;

                var connectorRoom = raidMap.Comp.Rooms[raidMap.Comp.Connectors[index].Room];
                aim = GetTileNearest(connectorRoom.Tiles, connectorRoom.Bounds.Center);
                break;
            case KsRaidTeleportTarget.Plant:
                if (!_raidPowerQuery.TryComp(raidMap.Owner, out var powerComponent) || powerComponent.PlantTiles.Count == 0)
                    return false;

                aim = powerComponent.PlantTiles[0];
                break;
            case KsRaidTeleportTarget.Beacon:
                if (raidMap.Comp.ExtractionTiles.Count == 0)
                    return false;

                aim = GetNearestExtractionTile(raidMap, gridComponent, callerUid);
                break;
            default:
                return false;
        }

        coordinates = _mapSystem.GridTileToLocal(raidMap.Comp.GridUid, gridComponent, FindOpenTile(raidMap.Comp.GridUid, gridComponent, aim));
        return true;
    }

    private Vector2i GetNearestExtractionTile(Entity<KsRaidMapComponent> raidMap, MapGridComponent gridComponent, EntityUid callerUid)
    {
        var tiles = raidMap.Comp.ExtractionTiles;
        if (Transform(callerUid).MapUid != raidMap.Owner)
            return tiles[0];

        var callerPosition = _transformSystem.GetWorldPosition(callerUid);
        var nearest = tiles[0];
        var nearestDistance = float.MaxValue;
        foreach (var tile in tiles)
        {
            var distance = (_mapSystem.GridTileToWorldPos(raidMap.Comp.GridUid, gridComponent, tile) - callerPosition).LengthSquared();
            if (distance >= nearestDistance)
                continue;

            nearest = tile;
            nearestDistance = distance;
        }

        return nearest;
    }

    private static Vector2i GetTileNearest(List<Vector2i> tiles, Vector2 aim)
    {
        var nearest = tiles.Count > 0 ? tiles[0] : Vector2i.Zero;
        var nearestDistance = float.MaxValue;
        foreach (var tile in tiles)
        {
            var distance = (new Vector2(tile.X + 0.5f, tile.Y + 0.5f) - aim).LengthSquared();
            if (distance >= nearestDistance)
                continue;

            nearest = tile;
            nearestDistance = distance;
        }

        return nearest;
    }

    /// <summary>
    ///     The tile itself if nothing that stops a mob stands on it, else the nearest tile that is free within a few
    ///         tiles (a machine's own tile is solid), else the tile.
    /// </summary>
    private Vector2i FindOpenTile(EntityUid gridUid, MapGridComponent gridComponent, Vector2i aim)
    {
        var best = aim;
        var bestDistance = int.MaxValue;
        for (var x = -OpenTileSearchRadius; x <= OpenTileSearchRadius; x++)
        {
            for (var y = -OpenTileSearchRadius; y <= OpenTileSearchRadius; y++)
            {
                var distance = x * x + y * y;
                var tile = aim + new Vector2i(x, y);
                if (distance >= bestDistance
                    || !_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef)
                    || tileRef.Tile.IsEmpty
                    || _turfSystem.IsTileBlocked(gridUid, tile, CollisionGroup.MobMask, grid: gridComponent))
                    continue;

                best = tile;
                bestDistance = distance;
            }
        }

        return best;
    }
}
