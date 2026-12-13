using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     <see cref="KsSectorDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsSectorDunGen gen, Dungeon dungeon, Vector2i position, HashSet<Vector2i> reservedTiles, Random random)
    {
        var preset = dungeon.KsPreset is { } presetId ? _prototype.Index(presetId) : null;

        if (preset?.KsBelt is not { } presetBelt)
            return;

        if (dungeon.KsCore is not { } core || dungeon.KsPresetRotation is not { } presetRotation)
        {
            _sawmill.Error($"{_gen}: preset {preset.ID} has a belt, but no core layer ran before {nameof(KsSectorDunGen)} to place it");
            return;
        }

        // The preset's squares and slots, turned as PrefabDunGen turned its packs.
        var presetTransform = Matrix3Helpers.CreateTransform(position, presetRotation);
        var sectors = new KsDungeonSectors
        {
            Core = core.Bounds,
            Belt = KsTurnPresetBox(presetBelt, presetTransform),
            Centre = new Vector2i((core.Bounds.Left + core.Bounds.Right) / 2, (core.Bounds.Bottom + core.Bounds.Top) / 2),
            Quartered = preset.KsSectors,
        };

        var gateRooms = KsConnectorRoomPool(gen.GateRooms, straightOnly: true);
        var (beltSlots, bulkheadSlots) = KsSortGateSlots(preset, sectors, presetTransform);

        if (!await KsPlaceBulkheadGates(gen, dungeon, sectors, gateRooms, bulkheadSlots, reservedTiles, random))
            return;

        if (!await KsPlaceBeltGates(gen, dungeon, sectors, core, gateRooms, beltSlots, reservedTiles, random))
            return;

        dungeon.KsSectors = sectors;
        dungeon.Rebuild();
    }

    /// <summary>
    ///     The preset's gate slots turned into grid tiles: the belt's, and each bulkhead's by number.
    /// </summary>
    private (List<Box2i> Belt, List<Box2i>[] Bulkheads) KsSortGateSlots(DungeonPresetPrototype preset, KsDungeonSectors sectors, Matrix3x2 presetTransform)
    {
        var beltSlots = new List<Box2i>();
        var bulkheadSlots = new List<Box2i>[4];

        for (var bulkhead = 0; bulkhead < 4; bulkhead++)
        {
            bulkheadSlots[bulkhead] = new List<Box2i>();
        }

        foreach (var gateSlot in preset.KsGates)
        {
            var slot = KsTurnPresetBox(gateSlot.Bounds, presetTransform);

            if (KsDungeonSectors.GateSlotDoors(slot) is not { } doors)
            {
                _sawmill.Error($"{_gen}: gate slot {gateSlot.Bounds} of preset {preset.ID} is not 3x5");
                continue;
            }

            if (gateSlot.Wall == KsGateWall.Belt)
            {
                beltSlots.Add(slot);
                continue;
            }

            var bulkhead = KsDungeonSectors.BulkheadBetween(sectors.AreaAt(doors.DoorA).Sector, sectors.AreaAt(doors.DoorB).Sector);

            if (bulkhead < 0)
            {
                _sawmill.Error($"{_gen}: bulkhead gate slot {gateSlot.Bounds} of preset {preset.ID} does not join two neighbouring sectors");
                continue;
            }

            bulkheadSlots[bulkhead].Add(slot);
        }

        return (beltSlots, bulkheadSlots);
    }

    /// <summary>
    ///     Bulkheads: as many gates as drawn for each, in its slots in a random order. False if the job was cancelled.
    /// </summary>
    private async Task<bool> KsPlaceBulkheadGates(
        KsSectorDunGen gen,
        Dungeon dungeon,
        KsDungeonSectors sectors,
        List<KsDungeonConnectorRoomPrototype> gateRooms,
        List<Box2i>[] bulkheadSlots,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        if (sectors.Quartered)
        {
            for (var bulkhead = 0; bulkhead < 4; bulkhead++)
            {
                var planned = random.Next(gen.MinBulkheadGates, gen.MaxBulkheadGates + 1);
                sectors.PlannedBulkheadGates[bulkhead] = planned;

                var slots = bulkheadSlots[bulkhead];
                random.Shuffle(slots);
                var built = 0;

                foreach (var slot in slots)
                {
                    if (built >= planned)
                        break;

                    if (KsTryPlaceGate(dungeon, sectors, gateRooms, slot, KsGateWall.Bulkhead, bulkhead, reservedTiles, random))
                        built++;

                    await SuspendDungeon();

                    if (!ValidateResume())
                        return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    ///     Belt: away round the core from every connector's outer door and from each other. False if the job was cancelled.
    /// </summary>
    private async Task<bool> KsPlaceBeltGates(
        KsSectorDunGen gen,
        Dungeon dungeon,
        KsDungeonSectors sectors,
        KsDungeonCore core,
        List<KsDungeonConnectorRoomPrototype> gateRooms,
        List<Box2i> beltSlots,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        sectors.PlannedBeltGates = random.Next(gen.MinBeltGates, gen.MaxBeltGates + 1);
        var connectorBearings = new List<Angle>();

        foreach (var connector in core.Connectors)
        {
            connectorBearings.Add(KsBearing(sectors.Centre, connector.OuterDoor + _grid.TileSizeHalfVector));
        }

        var beltCandidates = new List<Box2i>();

        foreach (var slot in beltSlots)
        {
            if (KsAllFarRound(KsBearing(sectors.Centre, slot.Center), connectorBearings, gen.MinConnectorAngle))
                beltCandidates.Add(slot);
        }

        random.Shuffle(beltCandidates);
        var gateBearings = new List<Angle>();

        foreach (var slot in beltCandidates)
        {
            if (gateBearings.Count >= sectors.PlannedBeltGates)
                break;

            var bearing = KsBearing(sectors.Centre, slot.Center);

            if (!KsAllFarRound(bearing, gateBearings, gen.MinBeltGateAngle))
                continue;

            if (KsTryPlaceGate(dungeon, sectors, gateRooms, slot, KsGateWall.Belt, bulkhead: -1, reservedTiles, random))
                gateBearings.Add(bearing);

            await SuspendDungeon();

            if (!ValidateResume())
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Puts a gate room in a slot (grid tiles) and records it. False, with an error (a config bug), if no gate room
    ///         fits the slot.
    /// </summary>
    private bool KsTryPlaceGate(
        Dungeon dungeon,
        KsDungeonSectors sectors,
        List<KsDungeonConnectorRoomPrototype> gateRooms,
        Box2i slot,
        KsGateWall wall,
        int bulkhead,
        HashSet<Vector2i> reservedTiles,
        Random random)
    {
        if (KsTryPlaceFixedDoorRoom(gateRooms, slot, Matrix3x2.Identity, outward: null, dungeon, reservedTiles, random) is not { } placed)
        {
            _sawmill.Error($"{_gen}: no gate room fits the {slot.Size} gate slot at {slot}");
            return false;
        }

        var (doorA, doorB) = (placed.Outer, placed.Inner);
        var (areaA, areaB) = (sectors.AreaAt(doorA), sectors.AreaAt(doorB));

        // A belt gate's first door is its outer one; a bulkhead gate's is the lower-numbered sector's.
        var swap = wall == KsGateWall.Belt
            ? areaA.Region != KsDungeonRegion.Outer
            : areaA.Sector > areaB.Sector;

        if (swap)
        {
            (doorA, doorB) = (doorB, doorA);
            (areaA, areaB) = (areaB, areaA);
        }

        sectors.Gates.Add(new KsDungeonGate(placed.Room, placed.Prototype.ID, wall, bulkhead, doorA, doorB, areaA, areaB, Joined: false));
        return true;
    }

    /// <summary>
    ///     A box of preset tiles turned into grid tiles by the preset's transform.
    /// </summary>
    private static Box2i KsTurnPresetBox(Box2i box, Matrix3x2 presetTransform)
    {
        var turned = presetTransform.TransformBox(new Box2(box.Left, box.Bottom, box.Right, box.Top));

        return new Box2i(
            (int) MathF.Round(turned.Left),
            (int) MathF.Round(turned.Bottom),
            (int) MathF.Round(turned.Right),
            (int) MathF.Round(turned.Top));
    }

    /// <summary>
    ///     The bearing of a point from a grid point.
    /// </summary>
    private static Angle KsBearing(Vector2i centre, Vector2 point)
    {
        return (point - centre).ToAngle();
    }

    /// <summary>
    ///     Whether a bearing is at least <paramref name="minimum"/> round from every one of <paramref name="others"/>.
    /// </summary>
    private static bool KsAllFarRound(Angle bearing, List<Angle> others, Angle minimum)
    {
        foreach (var other in others)
        {
            if (Math.Abs(Angle.ShortestDistance(bearing, other).Theta) < minimum.Theta)
                return false;
        }

        return true;
    }
}
