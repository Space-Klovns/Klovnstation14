using System.Numerics;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Shared.Procedural;

// Same-folder partial of Dungeon (CONTRIBUTING §3): the belt, sectors and gates KsSectorDunGen records.
public sealed partial class Dungeon
{
    /// <summary>
    ///     The quarter turn <c>PrefabDunGen</c> gave its preset, as <c>KsCoreDunGen</c> read it back from the rooms.
    ///         Null: not read (no core layer, or it could not tell).
    /// </summary>
    public Angle? KsPresetRotation;

    /// <summary>
    ///     The belt, sectors and gates <c>KsSectorDunGen</c> built. Null: none.
    /// </summary>
    public KsDungeonSectors? KsSectors;

    /// <summary>
    ///     The region of a room (<see cref="KsRegionOf"/>), and on a map with a belt where an outer room is: the belt
    ///         (<see cref="KsDungeonRegion.Belt"/>) or, outside it, its sector.
    /// </summary>
    public KsDungeonArea KsAreaOf(int roomIndex)
    {
        var region = KsRegionOf(roomIndex);

        if (region != KsDungeonRegion.Outer || KsSectors == null)
            return new KsDungeonArea(region, -1);

        return KsSectors.AreaAt(Rooms[roomIndex].Bounds.BottomLeft);
    }
}

/// <summary>
///     Where a tile or room is: its region, and for an outer one on a quartered map its sector (0 north-east, 1
///         north-west, 2 south-west, 3 south-east), else -1.
/// </summary>
public readonly record struct KsDungeonArea(KsDungeonRegion Region, int Sector)
{
    public static readonly KsDungeonArea Core = new(KsDungeonRegion.Core, -1);
    public static readonly KsDungeonArea Belt = new(KsDungeonRegion.Belt, -1);
}

/// <summary>
///     A dungeon cut into areas around its core: the core's square, the belt (a square around it, less the core) and
///         the ring outside the belt, quartered into sectors by the two axes through the core's centre. Areas never
///         share floor; the only ways between them are connector rooms (core and belt) and gate rooms (belt and a
///         sector, or two neighbouring sectors). Bulkhead <c>b</c> is the half-line between sector <c>b</c> and
///         <c>(b + 1) % 4</c>: 0 north, 1 west, 2 south, 3 east.
/// </summary>
public sealed class KsDungeonSectors
{
    /// <summary>
    ///     The core's square, in tiles, exclusive of its right and top.
    /// </summary>
    public Box2i Core;

    /// <summary>
    ///     The belt's outer square, in tiles, exclusive of its right and top; the belt is this less <see cref="Core"/>.
    /// </summary>
    public Box2i Belt;

    /// <summary>
    ///     The core's centre, a grid point: the axes that quarter the outer ring run through it.
    /// </summary>
    public Vector2i Centre;

    public bool Quartered;

    /// <summary>
    ///     How many belt gates the layer drew, so a layout can tell whether every one was built.
    /// </summary>
    public int PlannedBeltGates;

    /// <summary>
    ///     How many gates the layer drew for each bulkhead.
    /// </summary>
    public readonly int[] PlannedBulkheadGates = new int[4];

    public readonly List<KsDungeonGate> Gates = new();

    /// <summary>
    ///     The area a tile is in.
    /// </summary>
    public KsDungeonArea AreaAt(Vector2i tile)
    {
        if (DepthIn(Core, tile) >= 0)
            return KsDungeonArea.Core;

        if (DepthIn(Belt, tile) >= 0)
            return KsDungeonArea.Belt;

        if (!Quartered)
            return new KsDungeonArea(KsDungeonRegion.Outer, -1);

        var east = tile.X >= Centre.X;
        var north = tile.Y >= Centre.Y;
        var sector = north ? (east ? 0 : 1) : (east ? 3 : 2);
        return new KsDungeonArea(KsDungeonRegion.Outer, sector);
    }

    /// <summary>
    ///     Chebyshev steps from a tile to the nearest tile of another area: 1 when it touches one.
    /// </summary>
    public int DistanceToOtherArea(Vector2i tile)
    {
        var coreDepth = DepthIn(Core, tile);

        if (coreDepth >= 0)
            return coreDepth + 1;

        var beltDepth = DepthIn(Belt, tile);

        if (beltDepth >= 0)
            return Math.Min(-coreDepth, beltDepth + 1);

        var distance = -beltDepth;

        if (!Quartered)
            return distance;

        // To the nearest tile across each axis.
        var acrossX = tile.X >= Centre.X ? tile.X - Centre.X + 1 : Centre.X - tile.X;
        var acrossY = tile.Y >= Centre.Y ? tile.Y - Centre.Y + 1 : Centre.Y - tile.Y;
        return Math.Min(distance, Math.Min(acrossX, acrossY));
    }

    /// <summary>
    ///     Whether a room is a gate room.
    /// </summary>
    public bool IsGate(int roomIndex)
    {
        foreach (var gate in Gates)
        {
            if (gate.Room == roomIndex)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     The bulkhead between two neighbouring sectors, or -1 if they are not neighbours.
    /// </summary>
    public static int BulkheadBetween(int sectorA, int sectorB)
    {
        if (sectorA < 0 || sectorB < 0)
            return -1;

        if ((sectorA + 1) % 4 == sectorB)
            return sectorA;

        return (sectorB + 1) % 4 == sectorA ? sectorB : -1;
    }

    /// <summary>
    ///     A sectored preset's areas in its own tile coordinates. Null if it has no belt or no hole.
    /// </summary>
    public static KsDungeonSectors? FromPreset(DungeonPresetPrototype preset)
    {
        if (preset.KsBelt is not { } belt || preset.KsCoreHole is not { } hole)
            return null;

        return new KsDungeonSectors
        {
            Core = hole,
            Belt = belt,
            Centre = new Vector2i((hole.Left + hole.Right) / 2, (hole.Bottom + hole.Top) / 2),
            Quartered = preset.KsSectors,
        };
    }

    /// <summary>
    ///     The two doors of a gate slot, in the same coordinates as the slot: the tiles just past the middle of each
    ///         short end. Null unless the slot is 3x5 or 5x3.
    /// </summary>
    public static (Vector2i DoorA, Vector2i OutwardA, Vector2i DoorB, Vector2i OutwardB)? GateSlotDoors(Box2i slot)
    {
        if (slot.Width == 5 && slot.Height == 3)
            return (new Vector2i(slot.Left - 1, slot.Bottom + 1), Vector2i.Left, new Vector2i(slot.Right, slot.Bottom + 1), Vector2i.Right);

        if (slot.Width == 3 && slot.Height == 5)
            return (new Vector2i(slot.Left + 1, slot.Bottom - 1), Vector2i.Down, new Vector2i(slot.Left + 1, slot.Top), Vector2i.Up);

        return null;
    }

    /// <summary>
    ///     What is wrong with a preset's belt, sectors and gate slots, if anything; empty when sound. A pack slot lies in
    ///         one area, at least <paramref name="minPackDistance"/> from any other; a gate slot is 3x5 across its wall,
    ///         its room in that wall's two areas and a door past each short end in a different one of them, 2 tiles
    ///         clear of every other slot, with the tile past each door free of every slot's wall ring and at least
    ///         <paramref name="minPackDistance"/> from another area, so a corridor can reach it; every bulkhead has two
    ///         gate slots or more and the belt four or more; the belt and every sector have a pack slot.
    /// </summary>
    public static List<string> Validate(DungeonPresetPrototype preset, int minPackDistance = 4)
    {
        var problems = new List<string>();

        if (preset.KsBelt is not { } belt)
        {
            if (preset.KsSectors || preset.KsGates.Count > 0)
                problems.Add("ksSectors or ksGates without ksBelt");

            return problems;
        }

        if (preset.KsCoreHole is not { } hole)
        {
            problems.Add("ksBelt without ksCoreHole");
            return problems;
        }

        if (hole.Width % 2 != 0 || hole.Height % 2 != 0)
            problems.Add($"hole {hole} has an odd side, so its centre is not a grid point");

        if (belt.Left >= hole.Left || belt.Bottom >= hole.Bottom || belt.Right <= hole.Right || belt.Top <= hole.Top)
            problems.Add($"belt {belt} does not hold the hole {hole} with room to spare");

        var sectors = FromPreset(preset)!;
        var packAreas = new HashSet<KsDungeonArea>();

        foreach (var pack in preset.RoomPacks)
        {
            KsDungeonArea? packArea = null;
            var nearest = int.MaxValue;

            for (var x = pack.Left; x < pack.Right; x++)
            {
                for (var y = pack.Bottom; y < pack.Top; y++)
                {
                    var tile = new Vector2i(x, y);
                    var area = sectors.AreaAt(tile);
                    nearest = Math.Min(nearest, sectors.DistanceToOtherArea(tile));

                    if (packArea == null)
                        packArea = area;
                    else if (packArea != area)
                        problems.Add($"pack slot {pack} spans {packArea} and {area}");
                }
            }

            if (packArea is not { } slotArea)
                continue;

            if (slotArea.Region == KsDungeonRegion.Core)
                problems.Add($"pack slot {pack} is in the hole");

            if (nearest < minPackDistance)
                problems.Add($"pack slot {pack} is {nearest} from another area, under {minPackDistance}");

            packAreas.Add(slotArea);
        }

        var perBulkhead = new int[4];
        var beltGates = 0;

        foreach (var gate in preset.KsGates)
        {
            var slot = gate.Bounds;

            if (GateSlotDoors(slot) is not { } doors)
            {
                problems.Add($"gate slot {slot} is not 3x5 or 5x3");
                continue;
            }

            var (doorA, outwardA, doorB, outwardB) = doors;

            var areaA = sectors.AreaAt(doorA);
            var areaB = sectors.AreaAt(doorB);

            for (var x = slot.Left; x < slot.Right; x++)
            {
                for (var y = slot.Bottom; y < slot.Top; y++)
                {
                    var area = sectors.AreaAt(new Vector2i(x, y));

                    if (area != areaA && area != areaB)
                        problems.Add($"gate slot {slot} reaches {area}, beyond the areas of its doors");
                }
            }

            if (gate.Wall == KsGateWall.Belt)
            {
                beltGates++;
                var outerAndBelt = (areaA.Region == KsDungeonRegion.Outer && areaB == KsDungeonArea.Belt) ||
                                   (areaB.Region == KsDungeonRegion.Outer && areaA == KsDungeonArea.Belt);

                if (!outerAndBelt)
                    problems.Add($"belt gate slot {slot} has its doors in {areaA} and {areaB}, not the belt and outside it");
            }
            else
            {
                var bulkhead = sectors.Quartered && areaA.Region == KsDungeonRegion.Outer && areaB.Region == KsDungeonRegion.Outer
                    ? BulkheadBetween(areaA.Sector, areaB.Sector)
                    : -1;

                if (bulkhead < 0)
                    problems.Add($"bulkhead gate slot {slot} has its doors in {areaA} and {areaB}, not two neighbouring sectors");
                else
                    perBulkhead[bulkhead]++;
            }

            foreach (var pack in preset.RoomPacks)
            {
                if (TileDistance(slot, pack) < 3)
                    problems.Add($"gate slot {slot} is not 2 tiles clear of pack slot {pack}");
            }

            foreach (var other in preset.KsGates)
            {
                if (!ReferenceEquals(other, gate) && TileDistance(slot, other.Bounds) < 3)
                    problems.Add($"gate slot {slot} is not 2 tiles clear of gate slot {other.Bounds}");
            }

            foreach (var (door, outward) in new[] { (doorA, outwardA), (doorB, outwardB) })
            {
                var past = door + outward;
                var pastBox = new Box2i(past, past + Vector2i.One);

                foreach (var pack in preset.RoomPacks)
                {
                    if (TileDistance(pastBox, pack) < 2)
                        problems.Add($"gate slot {slot}: the tile past door {door} is on the wall of pack slot {pack}");
                }

                foreach (var other in preset.KsGates)
                {
                    if (!ReferenceEquals(other, gate) && TileDistance(pastBox, other.Bounds) < 2)
                        problems.Add($"gate slot {slot}: the tile past door {door} is on the wall of gate slot {other.Bounds}");
                }

                var distance = sectors.DistanceToOtherArea(past);
                if (distance < minPackDistance)
                    problems.Add($"gate slot {slot}: the tile past door {door} is {distance} from another area, under {minPackDistance}");
            }
        }

        if (beltGates < 4)
            problems.Add($"{beltGates} belt gate slots, under 4");

        if (sectors.Quartered)
        {
            for (var bulkhead = 0; bulkhead < 4; bulkhead++)
            {
                if (perBulkhead[bulkhead] < 2)
                    problems.Add($"bulkhead {bulkhead} has {perBulkhead[bulkhead]} gate slots, under 2");
            }

            for (var sector = 0; sector < 4; sector++)
            {
                if (!packAreas.Contains(new KsDungeonArea(KsDungeonRegion.Outer, sector)))
                    problems.Add($"sector {sector} has no pack slot");
            }
        }
        else if (!packAreas.Contains(new KsDungeonArea(KsDungeonRegion.Outer, -1)))
        {
            problems.Add("no pack slot outside the belt");
        }

        if (!packAreas.Contains(KsDungeonArea.Belt))
            problems.Add("the belt has no pack slot");

        return problems;
    }

    /// <summary>
    ///     How many tiles a box (exclusive of its right and top) is from a tile: 0 inside, -1 just outside, and so on
    ///         further out (negated Chebyshev distance); inside, its depth from the edge.
    /// </summary>
    private static int DepthIn(Box2i box, Vector2i tile)
    {
        var inside = Math.Min(
            Math.Min(tile.X - box.Left, box.Right - 1 - tile.X),
            Math.Min(tile.Y - box.Bottom, box.Top - 1 - tile.Y));

        if (inside >= 0)
            return inside;

        var outsideX = Math.Max(Math.Max(box.Left - tile.X, tile.X - (box.Right - 1)), 0);
        var outsideY = Math.Max(Math.Max(box.Bottom - tile.Y, tile.Y - (box.Top - 1)), 0);
        return -Math.Max(outsideX, outsideY);
    }

    /// <summary>
    ///     Chebyshev distance between the nearest tiles of two boxes (exclusive of their right and top); 0 if they
    ///         overlap.
    /// </summary>
    private static int TileDistance(Box2i a, Box2i b)
    {
        var dx = Math.Max(Math.Max(a.Left - (b.Right - 1), b.Left - (a.Right - 1)), 0);
        var dy = Math.Max(Math.Max(a.Bottom - (b.Top - 1), b.Bottom - (a.Top - 1)), 0);
        return Math.Max(dx, dy);
    }

    /// <summary>
    ///     The belt, sectors and gates of whichever dungeon has them, their room indices shifted as in
    ///         <see cref="KsDungeonCore.Flatten"/>. Null if none has them.
    /// </summary>
    public static KsDungeonSectors? Flatten(IReadOnlyList<Dungeon> dungeons)
    {
        var offset = 0;
        foreach (var dungeon in dungeons)
        {
            if (dungeon.KsSectors is { } sectors)
                return sectors.Shifted(offset);

            offset += dungeon.Rooms.Count;
        }

        return null;
    }

    private KsDungeonSectors Shifted(int roomOffset)
    {
        var shifted = new KsDungeonSectors
        {
            Core = Core,
            Belt = Belt,
            Centre = Centre,
            Quartered = Quartered,
            PlannedBeltGates = PlannedBeltGates,
        };

        Array.Copy(PlannedBulkheadGates, shifted.PlannedBulkheadGates, shifted.PlannedBulkheadGates.Length);

        foreach (var gate in Gates)
        {
            shifted.Gates.Add(gate with { Room = gate.Room + roomOffset });
        }

        return shifted;
    }
}

/// <summary>
///     A gate room: its index into <see cref="Dungeon.Rooms"/> and connector room prototype, the wall it crosses and,
///         for a bulkhead gate, which bulkhead (-1 for a belt gate). Its two doors and their areas:
///         <paramref name="DoorA"/> is the outer one for a belt gate, the lower-numbered sector's for a bulkhead gate.
///         <paramref name="Joined"/>: a corridor runs past each door.
/// </summary>
public record struct KsDungeonGate(
    int Room,
    ProtoId<KsDungeonConnectorRoomPrototype> Prototype,
    KsGateWall Wall,
    int Bulkhead,
    Vector2i DoorA,
    Vector2i DoorB,
    KsDungeonArea AreaA,
    KsDungeonArea AreaB,
    bool Joined);
