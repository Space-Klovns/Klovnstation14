using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Security;
using Content.Shared._KS14.FieldGenerator;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Security;

/// <summary>
///     Guards a freshly laid-out raid map as its theme says (<see cref="Place"/>): a gate or a pair of forcefield
///         generators at the outer door of every connector room of the core, and in the zones that ask for them gates
///         in narrow passages, rows of gates across hallways and belt gate rooms, and gates inside room doors
///         (KsRaidSecuritySystem.Gates.cs).
/// </summary>
/// <remarks>
///     Runs after the power plant and before the population. Every random choice comes from the
///         <see cref="System.Random"/> passed in, one stream, every chance drawn whatever the outcome, so one seed gives
///         one map. Past the connector fixtures, no gate is placed where it would take an insertion's last fixture-free
///         walk to an extraction (<see cref="KsRaidWayOutGuard"/>); past that, each fixture can be passed. A gate is
///         never hard, and a pair's generators can each be reached and switched off from both sides of the field.
///         The fixtures are loads of the raid's power bus (the data's doing), so cutting the plant drops them all.
/// </remarks>
public sealed partial class KsRaidSecuritySystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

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
        var run = new SecurityRun
        {
            RaidMap = raidMap,
            Grid = grid,
            Tiles = _raidTileSystem.ClassifyTiles(grid),
            Reserved = _raidReservations.Collect(
                raidMap,
                KsRaidReserve.Insertions,
                KsRaidReserve.Extractions,
                KsRaidReserve.Plant,
                KsRaidReserve.PowerGrid),
            LightTiles = _raidReservations.Collect(raidMap, KsRaidReserve.CorridorLights),
            Security = securityComponent,
            WayOut = new KsRaidWayOutGuard(raidMap.Comp, securityComponent.ReservedTiles),
        };
        KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Hazards, run.Reserved);

        // Sites that later fixtures keep their distance from; the plant is one.
        if (_raidPowerQuery.TryComp(raidMap.Owner, out var raidPowerComponent))
        {
            run.Sites.AddRange(raidPowerComponent.PlantTiles);
            run.PlantTiles.UnionWith(raidPowerComponent.PlantTiles);
        }

        if (theme.ConnectorSecurity is { } connectorSecurity)
            PlaceConnectorFixtures(run, connectorSecurity, random);

        if (hasPassages)
        {
            PlacePassageGates(run, theme, random);
            PlaceCheckpoints(run, theme, random);
            PlaceDoorwayGates(run, theme, random);
            PlaceRowGates(run, theme, random);
        }

        var summary = securityComponent.Fixtures
            .GroupBy(fixture => (fixture.Kind, fixture.Zone))
            .OrderBy(group => group.Key.Zone)
            .ThenBy(group => group.Key.Kind)
            .Select(group => $"{group.Key.Kind} zone {group.Key.Zone}: {group.Count()}");
        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {securityComponent.Fixtures.Count} security fixtures ({string.Join(", ", summary)})");
    }

    /// <summary>
    ///     What one <see cref="Place"/> works on and has placed so far.
    /// </summary>
    private sealed class SecurityRun
    {
        public required Entity<KsRaidMapComponent> RaidMap;
        public required Entity<MapGridComponent> Grid;
        public required Dictionary<Vector2i, KsRaidTileFlags> Tiles;

        /// <summary>
        ///     Tiles no fixture stands on: insertions, extractions, the plant, and every fixture placed.
        /// </summary>
        public required HashSet<Vector2i> Reserved;

        /// <summary>
        ///     Corridor light tiles: the gates added since the throats keep off them as well.
        /// </summary>
        public required HashSet<Vector2i> LightTiles;

        public required KsRaidSecurityComponent Security;
        public required KsRaidWayOutGuard WayOut;

        /// <summary>
        ///     Tiles that later fixtures keep their distance from: the plant and every fixture placed.
        /// </summary>
        public readonly List<Vector2i> Sites = new();

        public readonly HashSet<Vector2i> PlantTiles = new();
    }

    private void PlaceConnectorFixtures(SecurityRun run, KsRaidConnectorSecurity security, System.Random random)
    {
        var raidMap = run.RaidMap;
        var tiles = run.Tiles;
        var reserved = run.Reserved;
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
                && TryFindShieldRow(raidMap.Comp, roomTiles, connector.OuterDoor, inward, security.ShieldRowDepth, security.ShieldRowMinLength, generatorRange, tiles, reserved, out var row))
            {
                PlaceShieldPair(run, security.ShieldGenerator, row, room.Zone, index);
                PlaceConnectorLight(run, security, row);
                continue;
            }

            var gateTile = connector.OuterDoor + inward;
            if (!IsFree(tiles, reserved, gateTile))
                continue;

            PlaceGates(run, security.Gate, [gateTile], KsRaidSecurityKind.ConnectorGate, room.Zone, index);
            PlaceConnectorLight(run, security, [gateTile]);
        }
    }

    /// <summary>
    ///     The hazard light of a connector's gate or forcefield row, on the side or sides it is approached from; the
    ///         tiles it takes are kept clear of the fixtures placed after.
    /// </summary>
    private void PlaceConnectorLight(SecurityRun run, KsRaidConnectorSecurity security, List<Vector2i> siteTiles)
    {
        if (security.HazardLight is not { } hazardLight)
            return;

        run.Reserved.UnionWith(_hazardLightSystem.TryPlaceAtSite(
            run.RaidMap,
            run.Grid,
            run.Tiles,
            hazardLight,
            siteTiles,
            security.HazardLightBothSides));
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
    ///         be reached from either side of the field. The row is listed from its first end to its last. A row is
    ///         <paramref name="minLength"/> tiles or more, and spans no more than <paramref name="maxSpan"/>.
    /// </summary>
    private static bool TryFindShieldRow(
        KsRaidMapComponent raidMapComponent,
        HashSet<Vector2i> roomTiles,
        Vector2i outerDoor,
        Vector2i inward,
        int firstDepth,
        int minLength,
        float maxSpan,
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

            if (candidate.Count < minLength || candidate.Count - 1 > maxSpan)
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

    private void PlaceShieldPair(SecurityRun run, EntProtoId generatorId, List<Vector2i> row, int zone, int connectorIndex)
    {
        var generators = new List<EntityUid>
        {
            SpawnFixture(run.Grid, generatorId, row[0], KsTileMath.FacingAngle(row[1] - row[0])),
            SpawnFixture(run.Grid, generatorId, row[^1], KsTileMath.FacingAngle(row[^2] - row[^1])),
        };

        AddFixture(run, new KsRaidSecurityFixture(KsRaidSecurityKind.ConnectorForcefield, zone, row, generators, connectorIndex));
    }

    /// <summary>
    ///     A gate on each of <paramref name="gateTiles"/>, as one fixture.
    /// </summary>
    private void PlaceGates(
        SecurityRun run,
        EntProtoId gateId,
        List<Vector2i> gateTiles,
        KsRaidSecurityKind kind,
        int zone,
        int connectorIndex = -1)
    {
        var gates = new List<EntityUid>(gateTiles.Count);
        foreach (var tile in gateTiles)
        {
            gates.Add(SpawnFixture(run.Grid, gateId, tile, Angle.Zero));
        }

        AddFixture(run, new KsRaidSecurityFixture(kind, zone, gateTiles, gates, connectorIndex));
    }

    /// <remarks>
    ///     Every gate kind asks <see cref="SecurityRun.WayOut"/> before it gets here. The connector fixtures do not: the
    ///         core guards its connectors whatever that costs, and a core can be the only way between an insertion and
    ///         every extraction (the cored test dungeons are made so), where asking would leave the core unguarded.
    ///         Owner ruling: the core's connector guards are always placed, even where the core is the only route.
    ///         From here on the fixture's tiles are in the way of the walks the kinds after it are checked against.
    /// </remarks>
    private static void AddFixture(SecurityRun run, KsRaidSecurityFixture fixture)
    {
        run.WayOut.Block(fixture.Tiles);
        run.Reserved.UnionWith(fixture.Tiles);
        run.Sites.AddRange(fixture.Tiles);
        run.Security.ReservedTiles.UnionWith(fixture.Tiles);
        run.Security.Fixtures.Add(fixture);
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

    private float GetGeneratorRange(EntProtoId generatorId)
    {
        return ProtoMan.Index(generatorId).TryComp<KsFieldGeneratorComponent>(out var generatorComponent, Factory)
            ? generatorComponent.Range
            : 0f;
    }

    private void PlacePassageGates(SecurityRun run, KsRaidThemePrototype theme, System.Random random)
    {
        var raidMap = run.RaidMap;
        var tiles = run.Tiles;
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, run.Grid);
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
                || !IsFree(tiles, run.Reserved, tile)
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
            // Throat gates keep a way out like every other kind after the connector fixtures (the old-gate rule).
            var chanceRoll = random.NextDouble();
            if (chanceRoll >= security.Chance
                || perZone.GetValueOrDefault(zone) >= security.MaxPerZone
                || !IsSpaced(run, [tile], security.MinSpacing)
                || !run.WayOut.KeepsAWayOut([tile]))
            {
                continue;
            }

            perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
            PlaceGates(run, security.Gate, [tile], KsRaidSecurityKind.PassageGate, zone);
            PlaceGateLight(run, security, [tile]);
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
