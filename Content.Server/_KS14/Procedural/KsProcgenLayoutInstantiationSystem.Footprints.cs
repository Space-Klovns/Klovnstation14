using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using PhysicsTransform = Robust.Shared.Physics.Transform;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenLayoutInstantiationSystem
{
    [Dependency] private SharedTransformSystem _footprintTransforms = default!;
    [Dependency] private SharedContainerSystem _footprintContainers = default!;
    [Dependency] private SharedMapSystem _footprintMaps = default!;

    /// <summary>Check physical reservations and pinned entrance seams in the grid frame.</summary>
    internal string? InspectPinnedBoundaries(EntityUid mapUid, Entity<MapGridComponent> grid, IReadOnlyList<KsProcgenSelectedRoomInstance> rooms,
        IReadOnlyList<EntityUid> members, KsProcgenLayoutConnectivity connectivity, KsProcgenSourceWorkLedger? sourceWork,
        CancellationToken cancellationToken, IReadOnlyList<Vector2i>? unbuiltResidual = null)
    {
        var pinnedRooms = rooms.Where(room => room.ConstantRegionId != null).ToArray();
        if (pinnedRooms.Length == 0)
            return null;

        var cells = new Dictionary<Vector2i, string>();
        var owners = new Dictionary<EntityUid, string>();
        foreach (var room in pinnedRooms)
        {
            foreach (var tile in room.Instance.Terrain.Tiles)
                if (!cells.TryAdd(tile.Cell, room.OwnerId))
                    return "InvalidPinnedFixtureOwnership";
        }
        if (cells.Count == 0)
            return "InvalidPinnedFixtureOwnership";
        foreach (var room in rooms)
        foreach (var member in room.Instance.Members.Values)
            if (!owners.TryAdd(member, room.OwnerId))
                return "InvalidPinnedFixtureOwnership";

        var pinnedIds = pinnedRooms.Select(room => room.OwnerId).ToHashSet(StringComparer.Ordinal);
        var seamCells = new HashSet<Vector2i>();
        var doorOwners = new Dictionary<Vector2i, string>();
        var portsByCrossing = connectivity.Ports.ToLookup(port => (port.Threshold, port.OutsideApproach));
        var pending = unbuiltResidual?.ToHashSet();
        foreach (var port in connectivity.Ports.Where(port => pinnedIds.Contains(port.RoomId)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            seamCells.Add(port.Threshold);
            seamCells.Add(port.InsideApproach);
            doorOwners[port.Threshold] = port.RoomId;
            if (pending?.Contains(port.OutsideApproach) == true)
                continue;
            seamCells.Add(port.OutsideApproach);
            foreach (var opposite in portsByCrossing[(port.OutsideApproach, port.Threshold)])
                doorOwners[opposite.Threshold] = opposite.RoomId;
        }
        foreach (var cell in seamCells)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sourceWork?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                return "PinnedFixtureCellBudget";
            if (_footprintMaps.GetTileRef(grid.Owner, grid.Comp, cell).Tile.TypeId == 0)
                return cells.ContainsKey(cell) ? "PinnedPortSourceFloorMissing" : "PinnedPortNeighborBlocked";
        }

        var checkedCells = cells.Keys.Concat(seamCells).ToArray();
        var minX = checkedCells.Min(cell => cell.X);
        var minY = checkedCells.Min(cell => cell.Y);
        var maxX = checkedCells.Max(cell => cell.X);
        var maxY = checkedCells.Max(cell => cell.Y);
        var doors = new HashSet<Vector2i>();
        // Wall fixtures that meet a tile edge may include the standard physics skin.
        // Test the tile interior in tile-local coordinates to retain the inset far from the origin.
        var interior = new PolygonShape(radius: 0f);
        const float halfInterior = 0.5f - PhysicsConstants.PolygonRadius - PhysicsConstants.LinearSlop;
        interior.SetAsBox(halfInterior, halfInterior);
        var tilePose = new PhysicsTransform(new Vector2(0.5f, 0.5f), 0f);
        var probesRemaining = 65_536;
        var pairsRemaining = 16_384;
        foreach (var uid in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (uid == mapUid || uid == grid.Owner || _footprintContainers.IsEntityOrParentInContainer(uid))
                continue;
            owners.TryGetValue(uid, out var roomOwner);
            var pinnedOwner = roomOwner != null && pinnedIds.Contains(roomOwner);
            var isDoor = TryComp<DoorComponent>(uid, out var door);
            var observesFixtures = TryComp<FixturesComponent>(uid, out var fixtures) &&
                TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide;
            if (!isDoor && !observesFixtures)
                continue;

            var transform = Transform(uid);
            var relative = _footprintTransforms.GetRelativePositionRotation(transform, grid.Owner);
            Vector2i? doorThreshold = null;
            if (door != null && ValidFixtureBound(relative.Position.X) && ValidFixtureBound(relative.Position.Y))
            {
                var cell = new Vector2i((int) MathF.Floor(relative.Position.X), (int) MathF.Floor(relative.Position.Y));
                if (seamCells.Contains(cell))
                {
                    var center = new Vector2(cell.X + 0.5f, cell.Y + 0.5f);
                    if (!doorOwners.TryGetValue(cell, out var expectedOwner) || roomOwner != expectedOwner ||
                        transform.ParentUid != grid.Owner || !transform.Anchored || !doors.Add(cell) ||
                        Vector2.DistanceSquared(relative.Position, center) > PhysicsConstants.LinearSlop * PhysicsConstants.LinearSlop ||
                        door.State == DoorState.Welded)
                        return pinnedOwner ? "PinnedPortSourceDoorInvalid" : "PinnedPortNeighborBlocked";
                    // A door body may occupy its own threshold while it awaits operational validation.
                    doorThreshold = cell;
                }
            }

            if (!observesFixtures)
                continue;
            if (fixtures!.Fixtures.Count > 64)
                return "PinnedFixtureCountBudget";

            var pose = new PhysicsTransform(relative.Position, relative.Rotation);
            foreach (var fixture in fixtures.Fixtures.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!fixture.Hard)
                    continue;
                var blocksHumanoid = (fixture.CollisionLayer & (int) CollisionGroup.MobMask) != 0 ||
                    (fixture.CollisionMask & (int) CollisionGroup.MobLayer) != 0;
                var shape = fixture.Shape;
                if (shape.ChildCount is < 1 or > 64)
                    return "PinnedFixtureCountBudget";
                for (var child = 0; child < shape.ChildCount; child++)
                {
                    if (probesRemaining-- <= 0 || sourceWork?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                        return "PinnedFixtureCellBudget";
                    var bounds = shape.ComputeAABB(pose, child);
                    if (!ValidFixtureBound(bounds.Left) || !ValidFixtureBound(bounds.Bottom) ||
                        !ValidFixtureBound(bounds.Right) || !ValidFixtureBound(bounds.Top) ||
                        bounds.Left > bounds.Right || bounds.Bottom > bounds.Top)
                        return "InvalidPinnedFixtureBounds";

                    var left = (int) MathF.Floor(bounds.Left);
                    var bottom = (int) MathF.Floor(bounds.Bottom);
                    var right = (int) MathF.Floor(bounds.Right);
                    var top = (int) MathF.Floor(bounds.Top);
                    if (!pinnedOwner)
                    {
                        left = Math.Max(left, minX);
                        bottom = Math.Max(bottom, minY);
                        right = Math.Min(right, maxX);
                        top = Math.Min(top, maxY);
                    }
                    for (var y = bottom; y <= top; y++)
                    for (var x = left; x <= right; x++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (probesRemaining-- <= 0 || sourceWork?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                            return "PinnedFixtureCellBudget";
                        var cell = new Vector2i(x, y);
                        cells.TryGetValue(cell, out var tileOwner);
                        var trespass = pinnedOwner ? tileOwner != roomOwner : tileOwner != null;
                        var blocksSeam = blocksHumanoid && seamCells.Contains(cell) && doorThreshold != cell;
                        if (!trespass && !blocksSeam)
                            continue;
                        if (pairsRemaining-- <= 0 || sourceWork?.Spend(KsProcgenSourceWorkKind.FixturePairs) == false)
                            return "PinnedFixturePairBudget";
                        var localPose = new PhysicsTransform(pose.Position - new Vector2(x, y), pose.Quaternion2D);
                        if (shape.ChildCount != 1 || !KsProcgenConvexShapeOverlap.TryCheck(shape, localPose, interior, tilePose,
                                out var overlaps, out _))
                            return "UnsupportedPinnedFixtureShape";
                        if (!overlaps)
                            continue;
                        if (trespass)
                            return pinnedOwner ? "PinnedFixtureOutsideReservation" : "PinnedFixtureForeignOverlap";
                        return pinnedOwner ? "PinnedPortSourceBlocked" : "PinnedPortNeighborBlocked";
                    }
                }
            }
        }
        return null;
    }

    private static bool ValidFixtureBound(float bound) => float.IsFinite(bound) && Math.Abs(bound) <= 1_000_001f;
}
