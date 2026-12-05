using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Security;
using Content.Shared._KS14.FieldGenerator;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Security;

/// <summary>
///     Guards a freshly laid-out raid map as its theme says (<see cref="Place"/>): a gate or a pair of forcefield
///         generators at the outer door of every connector room of the core, and gates in the narrow passages of the
///         zones that ask for them.
/// </summary>
/// <remarks>
///     Runs after the power plant and before the population. Every random choice comes from the
///         <see cref="System.Random"/> passed in, one stream, every chance drawn whatever the outcome, so one seed gives
///         one map. The layout's reachability is not recomputed: each fixture can be passed. A gate is never hard, and
///         a pair's generators can each be reached and switched off from both sides of the field. The fixtures
///         are loads of the raid's power bus (the data's doing), so cutting the plant drops them all.
/// </remarks>
public sealed partial class KsRaidSecuritySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

    private static readonly Angle WorldVecOffset = Angle.FromDegrees(90);

    public void Place(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        var hasPassages = theme.Zones.Exists(zone => zone.PassageSecurity != null);
        if (theme.ConnectorSecurity == null && !hasPassages)
            return;

        var securityComponent = EnsureComp<KsRaidSecurityComponent>(raidMap.Owner);
        var tiles = _raidTileSystem.ClassifyTiles(grid);

        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant);

        // Sites that later fixtures keep their distance from; the plant is one.
        var sites = new List<Vector2i>();
        if (_raidPowerQuery.TryComp(raidMap.Owner, out var raidPowerComponent))
            sites.AddRange(raidPowerComponent.PlantTiles);

        if (theme.ConnectorSecurity is { } connectorSecurity)
            PlaceConnectorFixtures(raidMap, grid, connectorSecurity, tiles, reserved, sites, securityComponent, random);

        if (hasPassages)
            PlacePassageGates(raidMap, grid, theme, tiles, reserved, sites, securityComponent, random);

        var summary = securityComponent.Fixtures
            .GroupBy(fixture => (fixture.Kind, fixture.Zone))
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Kind)
            .Select(group => $"{group.Key.Kind} zone {group.Key.Zone}: {group.Count()}");
        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {securityComponent.Fixtures.Count} security fixtures ({string.Join(", ", summary)})");
    }

    private void PlaceConnectorFixtures(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidConnectorSecurity security,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites,
        KsRaidSecurityComponent securityComponent,
        System.Random random)
    {
        var generatorRange = GetGeneratorRange(security.ShieldGenerator);
        var totalWeight = security.GateWeight + security.ShieldGeneratorWeight;

        for (var index = 0; index < raidMap.Comp.Connectors.Count; index++)
        {
            // Both drawn whether or not they are used.
            var guardRoll = random.NextDouble();
            var kindRoll = random.NextDouble();
            if (guardRoll >= security.Chance)
                continue;

            var connector = raidMap.Comp.Connectors[index];
            var room = raidMap.Comp.Rooms[connector.Room];
            var roomTiles = new HashSet<Vector2i>(room.Tiles);
            if (!TryGetInward(connector.OuterDoor, roomTiles, out var inward))
                continue;

            var wantGate = totalWeight <= 0f || kindRoll * totalWeight < security.GateWeight;
            if (!wantGate
                && TryFindShieldRow(raidMap.Comp, roomTiles, connector.OuterDoor, inward, security.ShieldRowDepth, generatorRange, tiles, reserved, out var row))
            {
                PlaceShieldPair(grid, security.ShieldGenerator, row, room.Zone, index, reserved, sites, securityComponent);
                continue;
            }

            var gateTile = connector.OuterDoor + inward;
            if (!IsFree(tiles, reserved, gateTile))
                continue;

            PlaceGate(grid, security.Gate, gateTile, KsRaidSecurityKind.ConnectorGate, room.Zone, index, reserved, sites, securityComponent);
        }
    }

    /// <summary>
    ///     The step from a connector's outer door into its room: the door has exactly one neighbour that is a tile of the
    ///         room.
    /// </summary>
    private static bool TryGetInward(Vector2i outerDoor, HashSet<Vector2i> roomTiles, out Vector2i inward)
    {
        foreach (var offset in KsRaidTileSystem.Neighbours)
        {
            if (roomTiles.Contains(outerDoor + offset))
            {
                inward = offset;
                return true;
            }
        }

        inward = default;
        return false;
    }

    /// <summary>
    ///     A row of the room across the door's axis, <paramref name="firstDepth"/> or more tiles in, from wall to wall,
    ///         that a pair of generators on its two end tiles can close off: all of it free, no longer than the
    ///         generators' range, and with free reachable tiles on both sides of each end tile, so each generator can
    ///         be reached from either side of the field. The row is listed from its first end to its last.
    /// </summary>
    private static bool TryFindShieldRow(
        KsRaidMapComponent raidMapComponent,
        HashSet<Vector2i> roomTiles,
        Vector2i outerDoor,
        Vector2i inward,
        int firstDepth,
        float generatorRange,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        out List<Vector2i> row)
    {
        row = new List<Vector2i>();
        var across = new Vector2i(inward.Y, inward.X);

        for (var depth = Math.Max(2, firstDepth); ; depth++)
        {
            var center = outerDoor + inward * depth;
            if (!roomTiles.Contains(center))
                return false;

            var candidate = new List<Vector2i> { center };
            for (var tile = center - across; roomTiles.Contains(tile); tile -= across)
            {
                candidate.Insert(0, tile);
            }

            for (var tile = center + across; roomTiles.Contains(tile); tile += across)
            {
                candidate.Add(tile);
            }

            if (candidate.Count < 3 || candidate.Count - 1 > generatorRange)
                continue;

            if (!candidate.TrueForAll(tile => IsFree(tiles, reserved, tile)))
                continue;

            var sidesReachable = true;
            foreach (var end in new[] { candidate[0], candidate[^1] })
            {
                foreach (var side in new[] { end - inward, end + inward })
                {
                    sidesReachable &= roomTiles.Contains(side)
                                      && raidMapComponent.Distance.ContainsKey(side)
                                      && IsFree(tiles, reserved, side);
                }
            }

            if (!sidesReachable)
                continue;

            row = candidate;
            return true;
        }
    }

    private void PlaceShieldPair(
        Entity<MapGridComponent> grid,
        EntProtoId generatorId,
        List<Vector2i> row,
        int zone,
        int connectorIndex,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites,
        KsRaidSecurityComponent securityComponent)
    {
        var generators = new List<EntityUid>
        {
            SpawnFixture(grid, generatorId, row[0], GetFacing(row[1] - row[0])),
            SpawnFixture(grid, generatorId, row[^1], GetFacing(row[^2] - row[^1])),
        };

        reserved.UnionWith(row);
        sites.AddRange(row);
        securityComponent.ReservedTiles.UnionWith(row);
        securityComponent.Fixtures.Add(new KsRaidSecurityFixture(KsRaidSecurityKind.ConnectorForcefield, zone, row, generators, connectorIndex));
    }

    private void PlaceGate(
        Entity<MapGridComponent> grid,
        EntProtoId gateId,
        Vector2i tile,
        KsRaidSecurityKind kind,
        int zone,
        int connectorIndex,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites,
        KsRaidSecurityComponent securityComponent)
    {
        var gateUid = SpawnFixture(grid, gateId, tile, Angle.Zero);

        reserved.Add(tile);
        sites.Add(tile);
        securityComponent.ReservedTiles.Add(tile);
        securityComponent.Fixtures.Add(new KsRaidSecurityFixture(kind, zone, [tile], [gateUid], connectorIndex));
    }

    private EntityUid SpawnFixture(Entity<MapGridComponent> grid, EntProtoId prototypeId, Vector2i tile, Angle rotation)
    {
        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        var fixtureUid = SpawnAttachedTo(prototypeId, coordinates, rotation: rotation);

        // Hard fixtures are found by the tile they are anchored to.
        var transformComponent = Transform(fixtureUid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((fixtureUid, transformComponent));

        return fixtureUid;
    }

    /// <summary>
    ///     The rotation that makes a generator face <paramref name="direction"/>: zero is south, a quarter turn is east.
    /// </summary>
    private static Angle GetFacing(Vector2i direction)
    {
        return new Vector2(direction.X, direction.Y).ToAngle() + WorldVecOffset;
    }

    private float GetGeneratorRange(EntProtoId generatorId)
    {
        return ProtoMan.Index(generatorId).TryComp<KsFieldGeneratorComponent>(out var generatorComponent, Factory)
            ? generatorComponent.Range
            : 0f;
    }

    private void PlacePassageGates(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        List<Vector2i> sites,
        KsRaidSecurityComponent securityComponent,
        System.Random random)
    {
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, grid);
        var roomTiles = new HashSet<Vector2i>();
        foreach (var room in raidMap.Comp.Rooms)
        {
            roomTiles.UnionWith(room.Tiles);
        }

        var candidates = new List<(Vector2i Tile, int Zone, KsRaidPassageSecurity Security)>();
        foreach (var (tile, distance) in raidMap.Comp.Distance)
        {
            if (!zoneOfTile.TryGetValue(tile, out var zone)
                || theme.Zones[zone].PassageSecurity is not { } security
                || distance < security.SafeDistance
                || roomTiles.Contains(tile)
                || !IsFree(tiles, reserved, tile)
                || (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Door) != 0
                || !IsThroat(tiles, tile))
            {
                continue;
            }

            candidates.Add((tile, zone, security));
        }

        // The dictionary's order is not the seed's: nearest first, ties by tile.
        candidates.Sort((first, second) =>
        {
            var byDistance = raidMap.Comp.Distance[first.Tile].CompareTo(raidMap.Comp.Distance[second.Tile]);
            if (byDistance != 0)
                return byDistance;

            var byX = first.Tile.X.CompareTo(second.Tile.X);
            return byX != 0 ? byX : first.Tile.Y.CompareTo(second.Tile.Y);
        });

        var perZone = new Dictionary<int, int>();
        foreach (var (tile, zone, security) in candidates)
        {
            // Drawn for every candidate, so the stream does not depend on what the others came to.
            var chanceRoll = random.NextDouble();
            if (chanceRoll >= security.Chance
                || perZone.GetValueOrDefault(zone) >= security.MaxPerZone
                || sites.Exists(site => Math.Max(Math.Abs(site.X - tile.X), Math.Abs(site.Y - tile.Y)) < security.MinSpacing))
            {
                continue;
            }

            perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
            PlaceGate(grid, security.Gate, tile, KsRaidSecurityKind.PassageGate, zone, -1, reserved, sites, securityComponent);
        }
    }

    /// <summary>
    ///     A single tile of passage: walls (or the void) on both sides across one axis, and floor or a door on both
    ///         sides along the other.
    /// </summary>
    private static bool IsThroat(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        foreach (var along in new[] { new Vector2i(1, 0), new Vector2i(0, 1) })
        {
            var across = new Vector2i(along.Y, along.X);
            if (IsPassable(tiles, tile + along) && IsPassable(tiles, tile - along)
                && IsImpassable(tiles, tile + across) && IsImpassable(tiles, tile - across))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPassable(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door)) != 0;
    }

    private static bool IsImpassable(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) != 0;
    }

    /// <summary>
    ///     Nothing hard on the tile, and no fixture, insertion, extraction point or plant is to stand there.
    /// </summary>
    private static bool IsFree(Dictionary<Vector2i, KsRaidTileFlags> tiles, HashSet<Vector2i> reserved, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0 && !reserved.Contains(tile);
    }
}
