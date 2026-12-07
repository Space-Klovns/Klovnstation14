using System.Collections.Frozen;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Power.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using PhysicsTransform = Robust.Shared.Physics.Transform;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostPortObservation(string Id, int Thresholds, int SupportedThresholds, int ClearThresholds, int DoorThresholds,
    int OutsideApproaches, int SupportedOutsideApproaches, int ClearOutsideApproaches);

internal sealed record KsProcgenHostFrame(EntityUid Grid, EntityUid? Map, MapId MapId, EntityUid Parent,
    Vector2 Position, Angle Rotation, bool LightingEnabled);

internal sealed record KsProcgenHostSnapshot(KsProcgenHostFrame Frame, ulong RequestHash, KsProcgenGroupRouteContext RouteContext,
    IReadOnlyList<KsProcgenHostPortObservation> Ports, FrozenDictionary<Vector2i, Tile> Terrain,
    FrozenSet<Vector2i> ObstructedCells, FrozenSet<Vector2i> OccupiedAnchors, FrozenSet<Vector2i> DoorCells,
    FrozenSet<Vector2i> ConditionalDoorCells, int ScannedMembers, int FixtureCellProbes, KsProcgenHostElectricalInventory Electrical)
{
    internal IReadOnlyList<KsProcgenHostDoorReceiver> DoorReceivers { get; init; } = [];

    internal bool Matches(KsProcgenHostSnapshot fresh) =>
        Frame == fresh.Frame && RequestHash == fresh.RequestHash && Terrain.Count == fresh.Terrain.Count &&
        Terrain.All(entry => fresh.Terrain.TryGetValue(entry.Key, out var tile) && tile == entry.Value) &&
        ObstructedCells.SetEquals(fresh.ObstructedCells) && OccupiedAnchors.SetEquals(fresh.OccupiedAnchors) &&
        DoorCells.SetEquals(fresh.DoorCells) && ConditionalDoorCells.SetEquals(fresh.ConditionalDoorCells) &&
        Electrical.Matches(fresh.Electrical) && DoorReceivers.SequenceEqual(fresh.DoorReceivers);
}

/// <summary>Conservative same-grid passage evidence for a painted request. This is read authority only.</summary>
public sealed partial class KsProcgenHostSnapshotSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _transforms = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    internal bool TryCapture(EntityUid gridUid, KsProcgenRequest request, out KsProcgenHostSnapshot? snapshot,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        snapshot = null;
        if (!KsProcgenRequestSnapshot.TryCapture(ProtoMan, request, out var captured, out issue) ||
            !KsProcgenGeometry.TryNormalize(captured!.CopyRequest(), out var shape, out issue))
            return false;
        if (!TryComp<MapGridComponent>(gridUid, out var grid) || grid.TileSize != 1 ||
            !TryComp(gridUid, out TransformComponent? frame) || frame.MapUid == null ||
            EntityManager.IsQueuedForDeletion(gridUid) || Terminating(gridUid))
            return Reject("HostSnapshotUnitGridRequired", out issue);

        const int maximumTiles = 65_536;
        const int maximumMembers = 16_384;
        const int maximumFixtureProbes = 262_144;
        var hostFrame = CaptureFrame(gridUid, frame);
        var tiles = new Dictionary<Vector2i, Tile>();
        foreach (var tile in _maps.GetAllTiles(gridUid, grid))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (tiles.Count >= maximumTiles)
                return Reject("HostSnapshotTileBudget", out issue);
            if (Math.Abs((long) tile.GridIndices.X) > 1_000_000 || Math.Abs((long) tile.GridIndices.Y) > 1_000_000)
                return Reject("HostSnapshotTileRange", out issue);
            tiles.Add(tile.GridIndices, tile.Tile);
        }

        var obstructed = new HashSet<Vector2i>();
        var anchors = new HashSet<Vector2i>();
        var doors = new Dictionary<Vector2i, int>();
        var conditionalDoorObstructions = new HashSet<Vector2i>();
        var doorReceivers = new List<KsProcgenHostDoorReceiver>();
        var paintedThresholds = shape!.Entrances.SelectMany(entrance => entrance.ThresholdCells).ToHashSet();
        var cables = new List<KsProcgenHostCableFact>();
        var converters = new List<KsProcgenHostConverterFact>();
        var receivers = new List<KsProcgenHostReceiverFact>();
        var terminals = new List<KsProcgenHostTerminalFact>();
        var scannedMembers = 0;
        var fixtureProbes = 0;
        var pending = new Stack<EntityUid>();
        var visited = new HashSet<EntityUid>();
        pending.Push(gridUid);
        // Allow ordinary adjacent wall skins. Use tile-local coordinates so the inset does not disappear far from zero.
        var interior = new PolygonShape(radius: 0f);
        const float halfInterior = 0.5f - PhysicsConstants.PolygonRadius - PhysicsConstants.LinearSlop;
        interior.SetAsBox(halfInterior, halfInterior);
        var tilePose = new PhysicsTransform(new Vector2(0.5f, 0.5f), 0f);
        while (pending.TryPop(out var member))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (scannedMembers++ >= maximumMembers)
                return Reject("HostSnapshotMemberBudget", out issue);
            if (!visited.Add(member) || !TryComp(member, out TransformComponent? transform) ||
                transform.MapUid != frame.MapUid || EntityManager.IsQueuedForDeletion(member) || Terminating(member))
                return Reject("HostSnapshotMembershipDrift", out issue);
            using (var children = transform.ChildEnumerator)
            {
                while (children.MoveNext(out var child))
                {
                    if (pending.Count >= maximumMembers - scannedMembers)
                        return Reject("HostSnapshotMemberBudget", out issue);
                    pending.Push(child);
                }
            }
            if (member == gridUid || _containers.IsEntityOrParentInContainer(member))
                continue;
            if (HasComp<MapGridComponent>(member))
                return Reject("HostSnapshotNestedGridUnsupported", out issue);
            var relative = _transforms.GetRelativePositionRotation(transform, gridUid);
            var position = relative.Position;
            if (!ValidBound(position.X) || !ValidBound(position.Y))
                return Reject("HostSnapshotMemberRange", out issue);
            var anchor = new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y));
            var conditionalDoor = false;
            if (transform.ParentUid == gridUid && transform.Anchored && TryComp(member, out DoorComponent? door))
            {
                doors[anchor] = doors.GetValueOrDefault(anchor) + 1;
                conditionalDoor = door.State == DoorState.Closed && door.ClickOpen && paintedThresholds.Contains(anchor) &&
                    tiles.ContainsKey(anchor) && !shape.CanWrite(anchor) &&
                    KsProcgenOwnedStageSystem.IsStandardHostedAirlock(MetaData(member).EntityPrototype?.ID) &&
                    Vector2.DistanceSquared(position, new Vector2(anchor.X + 0.5f, anchor.Y + 0.5f)) <=
                    PhysicsConstants.LinearSlop * PhysicsConstants.LinearSlop;
                if (conditionalDoor && TryComp(member, out ApcPowerReceiverComponent? power) &&
                    TryComp(member, out ExtensionCableReceiverComponent? receiver) && receiver.ReceptionRange > 0 &&
                    float.IsFinite(power.Load) && power.Load > 0)
                    doorReceivers.Add(new(anchor, MetaData(member).EntityPrototype!.ID, receiver.ReceptionRange, power.Load));
            }
            if (!TryReadHostElectrical(member, anchor, relative.Rotation,
                    transform.ParentUid == gridUid && transform.Anchored && tiles.ContainsKey(anchor),
                    cables, converters, receivers, terminals, out var underfloorCable))
                return Reject("HostElectricalNodeBudget", out issue);
            if (shape!.CanWrite(anchor) && !underfloorCable && !HasComp<KsProcgenAreaCellComponent>(member) &&
                !HasComp<KsProcgenEntranceComponent>(member))
                anchors.Add(anchor);
            if (!TryComp<PhysicsComponent>(member, out var body) || !body.CanCollide ||
                !TryComp<FixturesComponent>(member, out var fixtures))
                continue;
            if (fixtures.Fixtures.Count > 64)
                return Reject("HostSnapshotFixtureBudget", out issue);

            var pose = new PhysicsTransform(relative.Position, relative.Rotation);
            foreach (var fixture in fixtures.Fixtures.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value))
            {
                if (!fixture.Hard || (fixture.CollisionLayer & (int) CollisionGroup.MobMask) == 0 &&
                    (fixture.CollisionMask & (int) CollisionGroup.MobLayer) == 0)
                    continue;
                var shapeFixture = fixture.Shape;
                if (shapeFixture.ChildCount is < 1 or > 64)
                    return Reject("HostSnapshotFixtureBudget", out issue);
                for (var childIndex = 0; childIndex < shapeFixture.ChildCount; childIndex++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (fixtureProbes++ >= maximumFixtureProbes)
                        return Reject("HostSnapshotFixtureCellBudget", out issue);
                    var bounds = shapeFixture.ComputeAABB(pose, childIndex);
                    if (!ValidBound(bounds.Left) || !ValidBound(bounds.Bottom) || !ValidBound(bounds.Right) ||
                        !ValidBound(bounds.Top) || bounds.Left > bounds.Right || bounds.Bottom > bounds.Top)
                        return Reject("HostSnapshotFixtureRange", out issue);
                    for (var y = (int) MathF.Floor(bounds.Bottom); y <= (int) MathF.Floor(bounds.Top); y++)
                    for (var x = (int) MathF.Floor(bounds.Left); x <= (int) MathF.Floor(bounds.Right); x++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (fixtureProbes++ >= maximumFixtureProbes)
                            return Reject("HostSnapshotFixtureCellBudget", out issue);
                        var cell = new Vector2i(x, y);
                        var blockers = conditionalDoor && cell == anchor ? conditionalDoorObstructions : obstructed;
                        if ((!tiles.ContainsKey(cell) && !shape.CanWrite(cell)) || blockers.Contains(cell))
                            continue;
                        var local = new PhysicsTransform(pose.Position - new Vector2(x, y), pose.Quaternion2D);
                        // Unclassified hard shapes conservatively withhold their broad-phase cells.
                        if (shapeFixture.ChildCount != 1 ||
                            !KsProcgenConvexShapeOverlap.TryCheck(shapeFixture, local, interior, tilePose, out var overlap, out _) || overlap)
                            blockers.Add(cell);
                    }
                }
            }
        }

        // Only the declared door's own occupied threshold may be provisionally routed.
        // A second door or independent hard fixture keeps the tile blocked.
        var conditional = conditionalDoorObstructions.Where(cell => doors[cell] == 1 && !obstructed.Contains(cell)).ToFrozenSet();
        obstructed.UnionWith(conditionalDoorObstructions);
        var clean = tiles.Keys.Where(cell => !obstructed.Contains(cell)).ToFrozenSet();
        var plannable = clean.Concat(conditional);
        var ports = shape!.Entrances.Select(port => new KsProcgenHostPortObservation(port.PortId,
            port.ThresholdCells.Count, port.ThresholdCells.Count(tiles.ContainsKey), port.ThresholdCells.Count(clean.Contains),
            port.ThresholdCells.Count(doors.ContainsKey),
            port.OutsideApproach.Count, port.OutsideApproach.Count(tiles.ContainsKey), port.OutsideApproach.Count(clean.Contains))).ToArray();
        var context = new KsProcgenGroupRouteContext(plannable.Where(shape.ContainsPreserved).ToFrozenSet(),
            plannable.Where(cell => !shape.ContainsTarget(cell)).ToFrozenSet(), FrozenSet<Vector2i>.Empty,
            HostContextComplete: false, PreservedContextComplete: shape.PreservedCells.Count == 0);
        if (CaptureFrame(gridUid, frame) != hostFrame)
            return Reject("HostSnapshotFrameDrift", out issue);
        snapshot = new(hostFrame, captured!.DeclarationHash, context, Array.AsReadOnly(ports), tiles.ToFrozenDictionary(),
            obstructed.ToFrozenSet(), anchors.ToFrozenSet(), doors.Keys.ToFrozenSet(), conditional, scannedMembers, fixtureProbes,
            new(cables, converters, receivers, terminals))
        {
            DoorReceivers = doorReceivers.Where(door => conditional.Contains(door.Cell))
                .OrderBy(door => door.Cell.Y).ThenBy(door => door.Cell.X).ToArray(),
        };
        return true;
    }

    private KsProcgenHostFrame CaptureFrame(EntityUid uid, TransformComponent transform)
    {
        var (position, rotation) = _transforms.GetWorldPositionRotation(transform);
        var lightingEnabled = TryComp(transform.MapUid, out MapComponent? map) && map.LightingEnabled;
        return new(uid, transform.MapUid, transform.MapID, transform.ParentUid, position, rotation, lightingEnabled);
    }

    private static bool ValidBound(float bound) => float.IsFinite(bound) && Math.Abs(bound) <= 1_000_001f;

    private static bool Reject(string code, out KsProcgenIssue? issue)
    {
        issue = new(code, "A finite unit-grid snapshot is required to inspect host approaches.");
        return false;
    }
}
