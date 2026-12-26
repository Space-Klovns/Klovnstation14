using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     <see cref="KsCoreDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsCoreDunGen gen, Dungeon dungeon, Vector2i position, HashSet<Vector2i> reservedTiles, Random random)
    {
        var layoutId = gen.Cores[random.Next(gen.Cores.Count)];
        var layout = _prototype.Index(layoutId);

        if (!KsTryReadCoreHole(layoutId, layout, dungeon, position, out var holeBounds, out var presetRotation))
            return;

        // The hole's centre, turned with the preset about the dungeon's position; then the core's own quarter turn
        // about that centre, which keeps a square in place.
        var holeCentre = position + presetRotation.RotateVec(holeBounds.Center).Rounded().Floored();
        var coreTransform = Matrix3Helpers.CreateTransform(holeCentre, random.Next(4) * Math.PI / 2);
        var halfExtent = new Vector2i(layout.HalfExtent, layout.HalfExtent);
        var core = new KsDungeonCore
        {
            Bounds = new Box2i(holeCentre - halfExtent, holeCentre + halfExtent),
            Layout = layoutId,
            MinConnectors = gen.MinConnectors,
        };
        dungeon.KsCore = core;

        if (!await KsPlaceCoreRooms(gen, layoutId, layout, dungeon, core, coreTransform, reservedTiles, random))
            return;

        await KsPlaceConnectors(gen, layout, dungeon, core, coreTransform, reservedTiles, random);
        dungeon.Rebuild();
    }

    /// <summary>
    ///     The preset's core hole and the quarter turn the preset was placed with, which is recorded on the dungeon. False,
    ///         with an error (a config bug), if the preset has no even square hole big enough for the layout or its turn
    ///         cannot be found.
    /// </summary>
    private bool KsTryReadCoreHole(
        ProtoId<KsDungeonCorePrototype> layoutId,
        KsDungeonCorePrototype layout,
        Dungeon dungeon,
        Vector2i position,
        out Box2i holeBounds,
        out Angle presetRotation)
    {
        holeBounds = default;
        presetRotation = default;
        var preset = dungeon.KsPreset is { } presetId ? _prototype.Index(presetId) : null;
        var hole = preset?.KsCoreHole;

        if (preset == null ||
            hole is not { } foundHole ||
            foundHole.Width != foundHole.Height ||
            foundHole.Width % 2 != 0 ||
            foundHole.Width / 2 < layout.HalfExtent)
        {
            _sawmill.Error($"{_gen}: core layout {layoutId} needs an even square hole of side {layout.HalfExtent * 2} in the preset, {dungeon.KsPreset} leaves {hole?.ToString() ?? "none"}");
            return false;
        }

        holeBounds = foundHole;

        if (KsFindPresetRotation(dungeon, preset, position) is not { } foundRotation)
        {
            _sawmill.Error($"{_gen}: the rooms of preset {preset.ID} are not where any quarter turn of it puts them, so its hole cannot be found");
            return false;
        }

        // Read once, here: later layers add rooms that no pack holds, after which the turn can no longer be inferred.
        presetRotation = foundRotation;
        dungeon.KsPresetRotation = presetRotation;
        return true;
    }

    /// <summary>
    ///     Fills each room slot of the core layout with a room that fits it. False if the job was cancelled.
    /// </summary>
    private async Task<bool> KsPlaceCoreRooms(
        KsCoreDunGen gen,
        ProtoId<KsDungeonCorePrototype> layoutId,
        KsDungeonCorePrototype layout,
        Dungeon dungeon,
        KsDungeonCore core,
        Matrix3x2 coreTransform,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        var coreRooms = KsRoomsBySize(gen.CoreRooms);
        var fallbackRooms = gen.FallbackCoreRooms == null ? null : KsRoomsBySize(gen.FallbackCoreRooms);
        var generatorRooms = gen.GeneratorRooms == null ? null : KsRoomsBySize(gen.GeneratorRooms);

        foreach (var slot in layout.Rooms)
        {
            var slotSize = new Vector2i(slot.Bounds.Width, slot.Bounds.Height);
            var isGenerator = slot.Role == KsDungeonCoreRoomRole.Generator;

            if (!KsTryPickRoom(slotSize, isGenerator ? generatorRooms : null, coreRooms, fallbackRooms, random, out var roomPrototype, out var turned))
            {
                KsFillSlot(slot.Bounds, coreTransform, gen, reservedTiles);
                _sawmill.Error($"{_gen}: no core room fits the {slotSize} slot of core layout {layoutId}, leaving it empty");
                continue;
            }

            // As PrefabDunGen: a square room any way round, any other the way it fits, either end first.
            Angle rotation;
            if (roomPrototype.Size.X == roomPrototype.Size.Y)
                rotation = random.Next(4) * Math.PI / 2;
            else
                rotation = (turned ? Math.PI / 2 : 0) + random.Next(2) * Math.PI;

            var roomTransform = Matrix3x2.Multiply(Matrix3Helpers.CreateTransform(slot.Bounds.Center, rotation), coreTransform);
            _dungeon.SpawnRoom(_gridUid, _grid, roomTransform, roomPrototype, reservedTiles);

            var roomIndex = dungeon.Rooms.Count;
            dungeon.AddRoom(KsBuildDungeonRoom(roomPrototype, roomTransform, reservedTiles));
            KsRegisterRoom(dungeon, roomIndex, roomPrototype, roomTransform);
            core.CoreRooms.Add(roomIndex);

            if (isGenerator)
                core.GeneratorRoom ??= roomIndex;

            await SuspendDungeon();

            if (!ValidateResume())
                return false;
        }

        return true;
    }

    /// <summary>
    ///     How <c>PrefabDunGen</c> turned the preset: the quarter turn about <paramref name="position"/> that puts every
    ///         room it placed inside one of the preset's room packs. Read back from the rooms, so no upstream code has
    ///         to record it. A preset that looks the same under two turns leaves its hole free under both.
    /// </summary>
    private static Angle? KsFindPresetRotation(Dungeon dungeon, DungeonPresetPrototype preset, Vector2i position)
    {
        if (dungeon.Rooms.Count == 0)
            return null;

        for (var turns = 0; turns < 4; turns++)
        {
            var rotation = new Angle(turns * Math.PI / 2);
            var transform = Matrix3Helpers.CreateTransform(position, rotation);
            var allInside = true;

            foreach (var room in dungeon.Rooms)
            {
                var inside = false;

                foreach (var pack in preset.RoomPacks)
                {
                    var bounds = transform.TransformBox(new Box2(pack.Left, pack.Bottom, pack.Right, pack.Top));
                    if (bounds.Contains(room.Center))
                    {
                        inside = true;
                        break;
                    }
                }

                if (!inside)
                {
                    allInside = false;
                    break;
                }
            }

            if (allInside)
                return rotation;
        }

        return null;
    }

    /// <summary>
    ///     A room for a slot: from the first pool with one of its size either way round, drawn at random. False if none
    ///         has. <paramref name="turned"/>: the room fits only turned a quarter.
    /// </summary>
    private static bool KsTryPickRoom(
        Vector2i slotSize,
        Dictionary<Vector2i, List<DungeonRoomPrototype>>? first,
        Dictionary<Vector2i, List<DungeonRoomPrototype>> second,
        Dictionary<Vector2i, List<DungeonRoomPrototype>>? third,
        Random random,
        out DungeonRoomPrototype room,
        out bool turned)
    {
        foreach (var pool in new[] { first, second, third })
        {
            if (pool == null)
                continue;

            if (pool.TryGetValue(slotSize, out var rooms))
            {
                room = rooms[random.Next(rooms.Count)];
                turned = false;
                return true;
            }

            if (pool.TryGetValue(new Vector2i(slotSize.Y, slotSize.X), out rooms))
            {
                room = rooms[random.Next(rooms.Count)];
                turned = true;
                return true;
            }
        }

        room = default!;
        turned = false;
        return false;
    }

    /// <summary>
    ///     Every room with a tag the whitelist names, by size, each list sorted by id so the draw is deterministic.
    /// </summary>
    private Dictionary<Vector2i, List<DungeonRoomPrototype>> KsRoomsBySize(EntityWhitelist whitelist)
    {
        var rooms = new Dictionary<Vector2i, List<DungeonRoomPrototype>>();

        foreach (var room in _prototype.EnumeratePrototypes<DungeonRoomPrototype>())
        {
            if (KsWhitelisted(whitelist, room))
                rooms.GetOrNew(room.Size).Add(room);
        }

        foreach (var list in rooms.Values)
        {
            list.Sort((x, y) => string.Compare(x.ID, y.ID, StringComparison.Ordinal));
        }

        return rooms;
    }

    /// <summary>
    ///     Whether a room has a tag the whitelist names; how <c>PrefabDunGen</c> reads its room whitelist.
    /// </summary>
    internal static bool KsWhitelisted(EntityWhitelist whitelist, DungeonRoomPrototype room)
    {
        if (whitelist.Tags == null)
            return false;

        foreach (var tag in whitelist.Tags)
        {
            if (room.Tags.Contains(tag))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Floors an empty room slot with the layer's fallback tile, if it has one.
    /// </summary>
    private void KsFillSlot(Box2i bounds, Matrix3x2 coreTransform, KsCoreDunGen gen, HashSet<Vector2i> reservedTiles)
    {
        if (gen.FallbackTile is not { } fallbackTile)
            return;

        var tiles = new List<(Vector2i, Tile)>();
        var tile = new Tile(_tileDefManager[fallbackTile].TileId);

        for (var x = bounds.Left; x < bounds.Right; x++)
        {
            for (var y = bounds.Bottom; y < bounds.Top; y++)
            {
                var index = Vector2.Transform(new Vector2(x, y) + _grid.TileSizeHalfVector, coreTransform).Floored();

                if (!reservedTiles.Contains(index))
                    tiles.Add((index, tile));
            }
        }

        _maps.SetTiles(_gridUid, _grid, tiles);
    }

    /// <summary>
    ///     The <see cref="DungeonRoom"/> of a room spawned with <paramref name="roomTransform"/>: its tiles, the ring
    ///         around them, centre and bounds. A copy of what <c>GeneratePrefabDunGen</c> works out per room.
    /// </summary>
    private DungeonRoom KsBuildDungeonRoom(DungeonRoomPrototype room, Matrix3x2 roomTransform, HashSet<Vector2i> reservedTiles)
    {
        var roomCenter = (room.Offset + room.Size / 2f) * _grid.TileSize;
        var roomTiles = new HashSet<Vector2i>(room.Size.X * room.Size.Y);
        var exterior = new HashSet<Vector2i>(room.Size.X * 2 + room.Size.Y * 2);
        var tileOffset = -roomCenter + _grid.TileSizeHalfVector;
        Box2i? mapBounds = null;

        for (var x = -1; x <= room.Size.X; x++)
        {
            for (var y = -1; y <= room.Size.Y; y++)
            {
                if (x != -1 && y != -1 && x != room.Size.X && y != room.Size.Y)
                    continue;

                var tilePos = Vector2.Transform(new Vector2i(x + room.Offset.X, y + room.Offset.Y) + tileOffset, roomTransform).Floored();

                if (reservedTiles.Contains(tilePos))
                    continue;

                exterior.Add(tilePos);
            }
        }

        var center = Vector2.Zero;

        for (var x = 0; x < room.Size.X; x++)
        {
            for (var y = 0; y < room.Size.Y; y++)
            {
                var roomTile = new Vector2i(x + room.Offset.X, y + room.Offset.Y);
                var tilePos = Vector2.Transform(roomTile + tileOffset, roomTransform);
                var tileIndex = tilePos.Floored();
                roomTiles.Add(tileIndex);

                mapBounds = mapBounds?.Union(tileIndex) ?? new Box2i(tileIndex, tileIndex);
                center += tilePos + _grid.TileSizeHalfVector;
            }
        }

        center /= roomTiles.Count;

        return new DungeonRoom(roomTiles, center, mapBounds!.Value, exterior);
    }
}
