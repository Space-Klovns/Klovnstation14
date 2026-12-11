using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Power;
using Content.Shared.Procedural;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     A district's strip: where it stands, and the machines and cable on it. A strip is a line of three free tiles in a
///         room, against a wall: the substation on the first, the area power receiver on the wall of the second, the bus
///         relay on the third. The core's strip is the same line with the plant's generator in front of it.
/// </summary>
public sealed partial class KsRaidPowerGridSystem
{
    private static readonly Direction[] WallSides = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     The tiles a strip takes: substation, area power receiver, relay.
    /// </summary>
    private const int StripLength = 3;

    /// <summary>
    ///     The plant's generator and then the core's strip, for <see cref="KsRaidPowerSystem.TryPower"/> to pick where it
    ///         stands in the generator's room (or the core's other rooms).
    /// </summary>
    public bool TryPickCoreSpot(
        KsRaidMapComponent raidMapComponent,
        List<int> rooms,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        System.Random random,
        out int roomIndex,
        out Vector2i[] spot)
    {
        return TryPickLine(raidMapComponent, rooms, tiles, reserved, random, StripLength + 1, needsJoinTile: false, out roomIndex, out spot);
    }

    private static bool TryPickLine(
        KsRaidMapComponent raidMapComponent,
        IReadOnlyList<int> rooms,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        System.Random random,
        int length,
        bool needsJoinTile,
        out int roomIndex,
        out Vector2i[] spot)
    {
        var roomTilesOf = new Dictionary<int, HashSet<Vector2i>>();

        IEnumerable<Vector2i[]> LinesAt(Vector2i tile)
        {
            foreach (var side in WallSides)
            {
                var line = new Vector2i[length];
                for (var step = 0; step < length; step++)
                {
                    line[step] = tile + side.ToIntVec() * step;
                }

                yield return line;
            }
        }

        bool Accepts(int room, Vector2i[] line, bool againstWall)
        {
            if (!roomTilesOf.TryGetValue(room, out var roomTiles))
            {
                roomTiles = [.. raidMapComponent.Rooms[room].Tiles];
                roomTilesOf[room] = roomTiles;
            }

            return TryGetMountSide(line, tiles, roomTiles, againstWall, out _)
                && (!needsJoinTile || roomTiles.Contains(GetJoinTile(line, ResolveMountSide(line, tiles, roomTiles))));
        }

        return KsRaidSpotPicker.TryPick(raidMapComponent, rooms, tiles, reserved, random, LinesAt, Accepts, out roomIndex, out spot);
    }

    /// <summary>
    ///     The wall the area power receiver of the line (on its second to last tile) hangs on: a side across the line with
    ///         a wall of the room's on it; if <paramref name="onEveryTile"/>, a side every tile of the line has a wall on.
    /// </summary>
    private static bool TryGetMountSide(
        Vector2i[] line,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> roomTiles,
        bool onEveryTile,
        out Direction side)
    {
        var along = line[1] - line[0];
        var apcTile = line[^2];
        foreach (var candidate in WallSides)
        {
            var across = candidate.ToIntVec();
            if (across.X * along.X + across.Y * along.Y != 0 || !IsWall(tiles, roomTiles, apcTile + across))
                continue;

            if (onEveryTile && !Array.TrueForAll(line, tile => IsWall(tiles, roomTiles, tile + across)))
                continue;

            side = candidate;
            return true;
        }

        side = Direction.Invalid;
        return false;
    }

    /// <summary>
    ///     The wall side a strip on <paramref name="line"/> mounts its area power receiver on: one every tile of the line has
    ///         a wall on if there is one, else the receiver's own.
    /// </summary>
    private static Direction ResolveMountSide(Vector2i[] line, Dictionary<Vector2i, KsRaidTileFlags> tiles, HashSet<Vector2i> roomTiles)
    {
        return TryGetMountSide(line, tiles, roomTiles, onEveryTile: true, out var onEvery)
            ? onEvery
            : TryGetMountSide(line, tiles, roomTiles, onEveryTile: false, out var onApc) ? onApc : Direction.Invalid;
    }

    /// <summary>
    ///     The tile across the line from its wall, beside the area power receiver's: where the district's low-voltage
    ///         cable meets the strip's.
    /// </summary>
    private static Vector2i GetJoinTile(Vector2i[] line, Direction wallSide)
    {
        return line[^2] - wallSide.ToIntVec();
    }

    private static bool IsWall(Dictionary<Vector2i, KsRaidTileFlags> tiles, HashSet<Vector2i> roomTiles, Vector2i tile)
    {
        return !roomTiles.Contains(tile) && tiles.TryGetValue(tile, out var flags) && (flags & KsRaidTileFlags.Blocked) != 0;
    }

    private static KsRaidStrip MakeStrip(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        int district,
        int roomIndex,
        Vector2i[] stripTiles)
    {
        HashSet<Vector2i> roomTiles = [.. raidMapComponent.Rooms[roomIndex].Tiles];
        var side = ResolveMountSide(stripTiles, tiles, roomTiles);

        return new KsRaidStrip
        {
            District = district,
            Channel = KsRaidDistricts.GetChannel(district),
            Room = roomIndex,
            Tiles = stripTiles,
            WallSide = side,
        };
    }

    /// <summary>
    ///     The strip of a district other than the core's, in its power room if the settings have one, else in the room of
    ///         the district farthest from the insertions that has a spot (<see cref="KsRaidSpotPicker"/>), drawn from
    ///         <paramref name="random"/>.
    /// </summary>
    private static bool TryPickStrip(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        int[] roomDistricts,
        int district,
        bool needsJoinTile,
        ProtoId<DungeonRoomPrototype>? powerRoom,
        System.Random random,
        out KsRaidStrip strip)
    {
        strip = null!;
        if (powerRoom is { } room)
            return TryPickPowerRoomStrip(raidMapComponent, tiles, reserved, roomDistricts, room, district, needsJoinTile, random, out strip);

        var rooms = GetStripRooms(raidMapComponent, roomDistricts, district);
        if (!TryPickLine(raidMapComponent, rooms, tiles, reserved, random, StripLength, needsJoinTile, out var roomIndex, out var spot))
            return false;

        strip = MakeStrip(raidMapComponent, tiles, district, roomIndex, spot);
        return true;
    }

    /// <summary>
    ///     The rooms of a district a strip may stand in, farthest from the insertions first: no gate, connector, core room,
    ///         generator room, breached room or one holding an insertion or extraction point, and none the theme's rooms
    ///         keep hazards out of.
    /// </summary>
    private static List<int> GetStripRooms(KsRaidMapComponent raidMapComponent, int[] roomDistricts, int district)
    {
        var rooms = new List<int>();
        for (var index = 0; index < roomDistricts.Length; index++)
        {
            var room = raidMapComponent.Rooms[index];
            if (roomDistricts[index] == district
                && room.Role == KsRaidRoomRole.Outer
                && !room.IsGenerator
                && (room.Hazard & KsRaidRoomHazard.Breached) == 0
                && KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards)
                && !room.Tiles.Exists(tile => raidMapComponent.InsertionTiles.Contains(tile) || raidMapComponent.ExtractionTiles.Contains(tile)))
            {
                rooms.Add(index);
            }
        }

        rooms.Sort((first, second) =>
        {
            var byDistance = raidMapComponent.Rooms[second].Distance.CompareTo(raidMapComponent.Rooms[first].Distance);
            return byDistance != 0 ? byDistance : first.CompareTo(second);
        });

        return rooms;
    }

    /// <summary>
    ///     A free tile of the strip's room beside its substation (not on the strip's line) for the trunk to end on, where
    ///         it is bare plating a saboteur can stand at; the first in tile order. Null if there is none.
    /// </summary>
    private static Vector2i? PickLeadTile(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        KsRaidStrip strip)
    {
        var roomTiles = new HashSet<Vector2i>(raidMapComponent.Rooms[strip.Room].Tiles);
        var candidates = new List<Vector2i>();
        foreach (var offset in KsRaidTileSystem.Neighbours)
        {
            var tile = strip.Tiles[0] + offset;
            if (roomTiles.Contains(tile)
                && !reserved.Contains(tile)
                && (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0)
            {
                candidates.Add(tile);
            }
        }

        candidates.Sort(KsTileOrder.Compare);
        return candidates.Count > 0 ? candidates[0] : null;
    }

    /// <summary>
    ///     Lays the cable and stands the machines of a strip. The strip's low-voltage cable touches nothing but itself
    ///         unless it is the core's and the plant joins the facility's network: every low-voltage cable on its tiles and
    ///         beside them is removed first, so no other district's power can reach its relay.
    /// </summary>
    private void SpawnStrip(
        Entity<MapGridComponent> grid,
        KsRaidPowerSettings power,
        KsRaidPowerGridSettings settings,
        KsRaidStrip strip,
        KsRaidPowerGridComponent gridComponent)
    {
        var isCore = strip.District == KsRaidDistricts.Core;
        var substationTile = strip.Tiles[0];
        var apcTile = strip.Tiles[1];
        var relayTile = strip.Tiles[2];
        if (!isCore || !power.JoinNetwork)
            IsolateLowVoltage(grid, gridComponent, [apcTile, relayTile]);

        SpawnAt(grid, settings.TrunkCable, substationTile);
        SpawnAt(grid, settings.FeederCable, substationTile);
        SpawnAt(grid, settings.FeederCable, apcTile);
        foreach (var tile in new[] { apcTile, relayTile })
        {
            if (!HasLowVoltageCable(grid, tile))
                SpawnAt(grid, power.Cable, tile);
        }

        strip.Substation = SpawnAt(grid, settings.Substation, substationTile);
        strip.Apc = SpawnAt(grid, settings.Apc, apcTile);
        _transformSystem.SetLocalRotation(strip.Apc, KsRaidTileSystem.GetWallMountRotation(strip.WallSide));
        strip.Relay = SpawnAt(grid, isCore ? power.Injector : settings.Relay, relayTile);

        if (!isCore && power.JoinNetwork)
            JoinStripToDistrict(grid, gridComponent, strip, power);

        if (!isCore && _sourceQuery.TryComp(strip.Relay, out var sourceComponent))
            _powerBusSystem.SetChannel((strip.Relay, sourceComponent), strip.Channel);
    }

    /// <summary>
    ///     Opens the strip's low-voltage cable to its district's: a cable on its join tile, which is no longer kept clear.
    /// </summary>
    private void JoinStripToDistrict(
        Entity<MapGridComponent> grid,
        KsRaidPowerGridComponent gridComponent,
        KsRaidStrip strip,
        KsRaidPowerSettings power)
    {
        var joinTile = GetJoinTile(strip.Tiles, strip.WallSide);
        gridComponent.IsolatedLowVoltageTiles.Remove(joinTile);
        strip.JoinTile = joinTile;
        if (!HasLowVoltageCable(grid, joinTile))
            SpawnAt(grid, power.Cable, joinTile);
    }

    private EntityUid SpawnAt(Entity<MapGridComponent> grid, EntProtoId prototype, Vector2i tile)
    {
        return SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
    }

    private bool HasLowVoltageCable(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.Apc)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Removes every low-voltage cable on <paramref name="tiles"/> and the tiles beside them, and keeps them as ones
    ///         the facility's network may not be laid on (<see cref="KsRaidPowerGridComponent.IsolatedLowVoltageTiles"/>).
    /// </summary>
    private void IsolateLowVoltage(Entity<MapGridComponent> grid, KsRaidPowerGridComponent gridComponent, Vector2i[] tiles)
    {
        var area = new HashSet<Vector2i>(tiles);
        foreach (var tile in tiles)
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                area.Add(tile + offset);
            }
        }

        var cables = new List<EntityUid>();
        foreach (var tile in area)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (_cableQuery.TryComp(anchoredUid, out var cableComponent) && cableComponent.CableType == CableType.Apc)
                    cables.Add(anchoredUid.Value);
            }
        }

        foreach (var cableUid in cables)
        {
            Del(cableUid);
        }

        gridComponent.IsolatedLowVoltageTiles.UnionWith(area);
    }
}
