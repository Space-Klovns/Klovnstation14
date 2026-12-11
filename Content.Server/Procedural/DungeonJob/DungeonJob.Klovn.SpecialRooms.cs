using System.Numerics;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Content.Shared.Procedural.DungeonGenerators;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3): PrefabDunGen's special rooms (PrefabDunGen.KsSpecialRooms).
// Every method here is a no-op, with no draw, when the layer asks for none.
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Where one special room goes: the packs of its slot that it fits, with the rects of each it fits in, then the
    ///         rect drawn once the slot's pack is chosen.
    /// </summary>
    private sealed class KsPlannedSpecialRoom(DungeonRoomPrototype room)
    {
        public readonly DungeonRoomPrototype Room = room;
        public readonly Dictionary<string, List<Box2i>> RectsByPack = new();
        public Box2i? Rect;
        public bool Placed;
    }

    /// <summary>
    ///     Gives each requested special room a slot of the preset, by preset slot index: one in its region with a pack
    ///         that has a rect the room fits (<see cref="KsRoomRules.FitsInPack"/>), drawn among those not taken by an
    ///         earlier request. A request no slot can take is recorded in <see cref="Dungeon.KsMissingSpecialRooms"/>.
    ///         Null, with no draw, if the layer asks for none.
    /// </summary>
    private Dictionary<int, KsPlannedSpecialRoom>? KsPlanSpecialRooms(
        PrefabDunGen prefab,
        DungeonPresetPrototype preset,
        Dictionary<Vector2i, List<DungeonRoomPackPrototype>> roomPackProtos,
        Dungeon dungeon,
        Random random)
    {
        if (prefab.KsSpecialRooms is not { Count: > 0 } requests)
            return null;

        var plan = new Dictionary<int, KsPlannedSpecialRoom>();
        var candidates = new List<(int Slot, KsPlannedSpecialRoom Planned)>();

        foreach (var request in requests)
        {
            var room = _prototype.Index(request.Room);
            candidates.Clear();

            for (var slot = 0; slot < preset.RoomPacks.Count; slot++)
            {
                if (plan.ContainsKey(slot) || !KsSlotInRegion(preset, preset.RoomPacks[slot], request.Region, request.Quarter))
                    continue;

                if (KsFitSpecialRoom(room, preset.RoomPacks[slot].Size, roomPackProtos) is { } planned)
                    candidates.Add((slot, planned));
            }

            if (candidates.Count == 0)
            {
                _sawmill.Warning($"{_gen} seed {_seed}: special room {request.Room} fits no {request.Region} slot of preset {preset.ID}");
                dungeon.KsMissingSpecialRooms.Add(request.Room);
                continue;
            }

            var (chosenSlot, chosen) = candidates[random.Next(candidates.Count)];
            plan[chosenSlot] = chosen;
        }

        return plan;
    }

    /// <summary>
    ///     Whether a preset slot (in preset tiles, right and top excluded) is in a special room's region, and in its
    ///         quarter of the preset if it asks for one (<see cref="KsSpecialRoomRequest.Quarter"/>).
    /// </summary>
    private static bool KsSlotInRegion(DungeonPresetPrototype preset, Box2i slot, KsSpecialRoomRegion region, int quarter = -1)
    {
        if (quarter >= 0)
        {
            var centre = new Vector2i((slot.Left + slot.Right) / 2, (slot.Bottom + slot.Top) / 2);
            if (KsDungeonSectors.FromPreset(preset)?.AreaAt(centre) is not { Region: KsDungeonRegion.Outer } area || area.Sector != quarter)
                return false;
        }

        return region switch
        {
            KsSpecialRoomRegion.Belt => preset.KsBelt is { } belt &&
                                        KsBoxContains(belt, slot) &&
                                        (preset.KsCoreHole is not { } hole || !KsBoxesOverlap(hole, slot)),
            KsSpecialRoomRegion.Outer => preset.KsBelt is not { } outerBelt || !KsBoxesOverlap(outerBelt, slot),
            _ => true,
        };
    }

    /// <summary>
    ///     The packs of a slot's size, either way round as <c>PrefabDunGen</c> takes them, that have a rect the room
    ///         fits, and those rects. Null if none has.
    /// </summary>
    private static KsPlannedSpecialRoom? KsFitSpecialRoom(
        DungeonRoomPrototype room,
        Vector2i slotSize,
        Dictionary<Vector2i, List<DungeonRoomPackPrototype>> roomPackProtos)
    {
        var planned = new KsPlannedSpecialRoom(room);
        var sizes = slotSize.X == slotSize.Y ? new[] { slotSize } : new[] { slotSize, new Vector2i(slotSize.Y, slotSize.X) };

        foreach (var size in sizes)
        {
            if (!roomPackProtos.TryGetValue(size, out var packs))
                continue;

            foreach (var pack in packs)
            {
                foreach (var rect in pack.Rooms)
                {
                    if (KsRoomRules.FitsInPack(room, rect, pack.Size).Count == 0)
                        continue;

                    if (!planned.RectsByPack.TryGetValue(pack.ID, out var rects))
                    {
                        rects = new List<Box2i>();
                        planned.RectsByPack[pack.ID] = rects;
                    }

                    rects.Add(rect);
                }
            }
        }

        return planned.RectsByPack.Count > 0 ? planned : null;
    }

    /// <summary>
    ///     For a slot planned for a special room, keeps only the packs the room fits, before <c>PrefabDunGen</c>
    ///         shuffles them.
    /// </summary>
    private static void KsFilterPlannedPacks(Dictionary<int, KsPlannedSpecialRoom>? plan, int slot, List<DungeonRoomPackPrototype> availablePacks)
    {
        if (plan == null || !plan.TryGetValue(slot, out var planned))
            return;

        availablePacks.RemoveAll(pack => !planned.RectsByPack.ContainsKey(pack.ID));
    }

    /// <summary>
    ///     Once a planned slot's pack is chosen, draws which of its rects the special room takes.
    /// </summary>
    private static void KsPickPlannedRect(Dictionary<int, KsPlannedSpecialRoom>? plan, int slot, DungeonRoomPackPrototype pack, Random random)
    {
        if (plan == null || !plan.TryGetValue(slot, out var planned))
            return;

        var rects = planned.RectsByPack[pack.ID];
        planned.Rect = rects[random.Next(rects.Count)];
    }

    /// <summary>
    ///     Places the special room planned for this rect of this slot, if there is one, in place of the ordinary room
    ///         <c>PrefabDunGen</c> would draw there: turned a way its rules allow, drawn among those, registered with its
    ///         door rules (<see cref="KsRegisterRoom"/>) and recorded in <see cref="Dungeon.KsSpecialRooms"/>.
    /// </summary>
    private bool KsTrySpawnSpecialRoom(
        Dictionary<int, KsPlannedSpecialRoom>? plan,
        int slot,
        Box2i rect,
        DungeonRoomPackPrototype pack,
        Matrix3x2 packTransform,
        Matrix3x2 dungeonTransform,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        if (plan == null || !plan.TryGetValue(slot, out var planned) || planned.Placed || planned.Rect != rect)
            return false;

        var room = planned.Room;
        var turns = KsRoomRules.FitsInPack(room, rect, pack.Size);
        var rotation = new Angle(turns[random.Next(turns.Count)] * Math.PI / 2);

        // As PrefabDunGen places an ordinary room.
        var packCenter = (Vector2) pack.Size / 2;
        var roomTransform = Matrix3Helpers.CreateTransform(rect.Center - packCenter, rotation);
        var dungeonMatty = Matrix3x2.Multiply(Matrix3x2.Multiply(roomTransform, packTransform), dungeonTransform);
        _dungeon.SpawnRoom(_gridUid, _grid, dungeonMatty, room, reservedTiles);

        var roomIndex = dungeon.Rooms.Count;
        dungeon.AddRoom(KsBuildDungeonRoom(room, dungeonMatty, reservedTiles));
        KsRegisterRoom(dungeon, roomIndex, room, dungeonMatty);
        dungeon.KsSpecialRooms.Add(new KsDungeonSpecialRoom(roomIndex, room.ID));
        planned.Placed = true;
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="outer"/> holds all of <paramref name="inner"/>; both exclude their right and top.
    /// </summary>
    private static bool KsBoxContains(Box2i outer, Box2i inner)
    {
        return inner.Left >= outer.Left && inner.Right <= outer.Right && inner.Bottom >= outer.Bottom && inner.Top <= outer.Top;
    }

    /// <summary>
    ///     Whether two boxes share a tile; both exclude their right and top.
    /// </summary>
    private static bool KsBoxesOverlap(Box2i a, Box2i b)
    {
        return a.Left < b.Right && b.Left < a.Right && a.Bottom < b.Top && b.Bottom < a.Top;
    }
}
