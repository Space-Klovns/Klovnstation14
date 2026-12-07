using System.Linq;
using System.Collections.Immutable;
using System.Numerics;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Containers;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.Procedural;

public enum KsProcgenRoomFixtureStatus : byte
{
    Observed,
    Rejected,
    InvalidInput,
    BudgetExceeded,
    UnsupportedContent,
}

public sealed record KsProcgenDoorPreflight(Vector2i Cell, string Result);

public sealed record KsProcgenActorEntranceLane(string PortId, Vector2i Threshold,
    KsProcgenRoomFixtureStatus Status, string Reason);

/// <summary>Fresh geometry/filter observation; no joints, event vetoes, settling, door use or publication proof.</summary>
public sealed record KsProcgenRoomFixtureReport(KsProcgenRoomFixtureStatus Status, string Reason,
    int ScannedEntities, int FixturePairs, int ExpandedCells, int FloorProbes,
    IReadOnlyList<Vector2i> ReachedTerminals)
{
    public int ReferenceReadbackWork { get; init; }
    public int WitnessSteps { get; init; }
    public IReadOnlyList<IReadOnlyList<Vector2i>> CardinalPaths { get; init; } = [];
    public IReadOnlyList<KsProcgenDoorPreflight> Doors { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<Vector2i>> ConditionalDoorPaths { get; init; } = [];
    public IReadOnlyList<KsProcgenActorEntranceLane> EntranceLanes { get; init; } = [];
    public string? ConfigurationId { get; init; }
    public int ObservedNetworks { get; init; }
    public IReadOnlyList<string> FailedGroups { get; init; } = [];
    public bool IsolationObserved { get; init; }
    public Vector2i? ForbiddenNetworkRoot { get; init; }
    public bool EngineAccessVerified => false;
    public bool Published => false;
}

/// <summary>
/// Inspects initialized owned room scenes without stepping physics or moving an actor. Continuous
/// fixture sweeps model fixed-orientation cardinal translations, with conservative full-floor bounds.
/// Doors, vaulting, joints and operational interaction are deliberately separate validation gates.
/// </summary>
public sealed partial class KsProcgenRoomFixtureSystem : EntitySystem
{
    [Dependency] private KsProcgenAssemblyStageSystem _stages = default!;
    [Dependency] private KsProcgenOwnedStageSystem _ownedStages = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    private sealed record Shape(EntityUid Owner, IPhysShape Geometry, Transform Pose, int Layer, int Mask);
    private sealed record SceneView(KsProcgenStageHandle? Stage, EntityUid GridUid,
        IReadOnlySet<Vector2i> Floor, IReadOnlySet<Vector2i> Blocked, IReadOnlySet<EntityUid> StructuralWalls,
        Angle? ActorGridRotation = null);

    private static SceneView? View(KsProcgenAssemblyStage stage) => stage?.Terrain is not { } terrain ||
        stage.GridUid is not { } gridUid ? null : new(stage, gridUid, terrain.Floor,
            stage.DeclaredBlockingCells.Union(terrain.Blocked).ToHashSet(), stage.Walls.Values.ToHashSet());

    private static SceneView? View(KsProcgenOwnedStage stage) => stage == null ? null :
        new(stage, stage.GridUid, stage.Scene.Floor, stage.Scene.Blocked,
            stage.Scene.Entities.Select((entity, index) => (entity, index))
                .Where(entry => entry.entity.Kind is KsProcgenOwnedSceneEntityKind.Wall or KsProcgenOwnedSceneEntityKind.Window)
                .Select(entry => stage.Entities[entry.index]).ToHashSet());

    public KsProcgenRoomFixtureReport Check(KsProcgenAssemblyStage stage,
        int maximumFixturePairs = 16_384, int maximumScannedEntities = 131_072) =>
        Check(View(stage), maximumFixturePairs, maximumScannedEntities);

    public KsProcgenRoomFixtureReport Check(KsProcgenOwnedStage stage,
        int maximumFixturePairs = 16_384, int maximumScannedEntities = 131_072) =>
        Check(View(stage), maximumFixturePairs, maximumScannedEntities);

    private KsProcgenRoomFixtureReport Check(SceneView? view, int maximumFixturePairs, int maximumScannedEntities)
    {
        var work = new Work(maximumFixturePairs, maximumScannedEntities, 0, 0);
        if (!ValidBudget(work))
            return work.Report("InvalidRoomFixtureBudget");
        if (!TryScene(view, work, out var scene, out var issue))
            return work.Report(issue!);
        var structuralWalls = view!.StructuralWalls;
        for (var first = 0; first < scene.Count; first++)
        for (var second = first + 1; second < scene.Count; second++)
        {
            var a = scene[first];
            var b = scene[second];
            // A declared wall lattice is a structural union: neighboring wall fixture skins
            // may touch/overlap. Every wall remains an obstacle for members and actor sweeps.
            if (a.Owner == b.Owner || structuralWalls.Contains(a.Owner) && structuralWalls.Contains(b.Owner))
                continue;
            if (!Pair(a, a.Pose, Vector2.Zero, b, work, out var overlaps, out issue))
                return work.Report(issue!);
            if (overlaps)
                return work.Report("RoomHardFixtureOverlap");
        }
        return work.Report("RoomMemberHardFixturesDisjoint", observed: true);
    }

    public KsProcgenRoomFixtureReport CheckCardinalAccess(KsProcgenAssemblyStage stage, EntityUid actorUid,
        Vector2i root, IReadOnlyList<Vector2i> terminals, int maximumFixturePairs = 16_384,
        int maximumScannedEntities = 131_072, int maximumExpandedCells = 4096, int maximumFloorProbes = 65_536) =>
        CheckCardinalAccess(View(stage), actorUid, root, terminals, maximumFixturePairs, maximumScannedEntities,
            maximumExpandedCells, maximumFloorProbes);

    public KsProcgenRoomFixtureReport CheckCardinalAccess(KsProcgenOwnedStage stage, EntityUid actorUid,
        Vector2i root, IReadOnlyList<Vector2i> terminals, int maximumFixturePairs = 16_384,
        int maximumScannedEntities = 131_072, int maximumExpandedCells = 4096, int maximumFloorProbes = 65_536) =>
        CheckCardinalAccess(View(stage), actorUid, root, terminals, maximumFixturePairs, maximumScannedEntities,
            maximumExpandedCells, maximumFloorProbes);

    private KsProcgenRoomFixtureReport CheckCardinalAccess(SceneView? view, EntityUid actorUid,
        Vector2i root, IReadOnlyList<Vector2i> terminals, int maximumFixturePairs,
        int maximumScannedEntities, int maximumExpandedCells, int maximumFloorProbes,
        int maximumReferenceReadbackWork = KsProcgenReferenceReadbackWork.DefaultMaximum,
        bool capturePaths = false, int maximumWitnessSteps = 65_536, List<Shape>? inspectedScene = null,
        Func<Vector2i, Vector2i, bool>? permittedStep = null,
        IReadOnlyDictionary<EntityUid, DoorApproach>? conditionalDoors = null,
        IReadOnlySet<Vector2i>? forbiddenTerminals = null)
    {
        var work = new Work(maximumFixturePairs, maximumScannedEntities, maximumExpandedCells, maximumFloorProbes,
            maximumReferenceReadbackWork: maximumReferenceReadbackWork, sourceWork: view?.Stage switch
            {
                KsProcgenOwnedStage owned => owned.NativeWork,
                KsProcgenSourceStage source => source.SourceWork,
                KsProcgenHybridStage hybrid => hybrid.SourceWork,
                _ => null,
            });
        if (!ValidBudget(work) || view == null || terminals == null || terminals.Count is < 1 or > 4096 ||
            maximumWitnessSteps is < 0 or > 262_144)
            return work.Report("InvalidRoomFixtureInput");
        List<Shape> scene; string? issue = null;
        if (inspectedScene != null) scene = inspectedScene;
        else if (!TryScene(view, work, out scene, out issue)) return work.Report(issue!);
        if (!view!.Floor.Contains(root) || terminals.Any(cell => !view.Floor.Contains(cell)) ||
            !TryComp(actorUid, out MetaDataComponent? actorMetadata) ||
            actorMetadata.EntityLifeStage != EntityLifeStage.MapInitialized ||
            EntityManager.IsQueuedForDeletion(actorUid) || !TryComp(actorUid, out TransformComponent? _))
            return work.Report("InvalidRoomActorInput");
        if (_containers.TryGetContainingContainer(actorUid, out _))
            return work.Report("RoomActorContained");
        var actor = new List<Shape>();
        var actorPose = view.ActorGridRotation is { } relativeAngle ? new Transform(Vector2.Zero, relativeAngle) : (Transform?) null;
        if (!AddShapes(actorUid, actor, out issue, actorPose) || actor.Count is < 1 or > 8)
            return work.Report(issue ?? "RoomActorFixturesUnavailable");
        if (scene.Any(shape => shape.Owner == actorUid))
            return work.Report("RoomActorMustBeExternal");
        var floor = view.Floor;
        var blocked = view.Blocked;
        var visits = new HashSet<Vector2i>();
        var parents = new Dictionary<Vector2i, Vector2i>();
        var queue = new Queue<Vector2i>();
        var edgeCache = new Dictionary<(Vector2i, Vector2i), bool>();
        var desired = terminals.ToHashSet();
        bool Clear(Vector2i from, Vector2i to, out bool clear)
        {
            clear = false;
            if (blocked.Contains(from) || blocked.Contains(to))
                return true;
            var translation = new Vector2(to.X - from.X, to.Y - from.Y);
            foreach (var shape in actor)
            {
                var pose = new Transform(new Vector2(from.X + 0.5f, from.Y + 0.5f), shape.Pose.Quaternion2D);
                var startBounds = shape.Geometry.ComputeAABB(pose, 0);
                var endBounds = shape.Geometry.ComputeAABB(new Transform(pose.Position + translation, pose.Quaternion2D), 0);
                var left = Math.Min(startBounds.Left, endBounds.Left);
                var right = Math.Max(startBounds.Right, endBounds.Right);
                var bottom = Math.Min(startBounds.Bottom, endBounds.Bottom);
                var top = Math.Max(startBounds.Top, endBounds.Top);
                if (!float.IsFinite(left) || !float.IsFinite(right) || !float.IsFinite(bottom) || !float.IsFinite(top) ||
                    Math.Abs(left) > 1_000_001f || Math.Abs(right) > 1_000_001f ||
                    Math.Abs(bottom) > 1_000_001f || Math.Abs(top) > 1_000_001f ||
                    right - left > 16f || top - bottom > 16f)
                {
                    issue = "UnsupportedRoomActorBounds";
                    return false;
                }
                // Conservative: the entire swept AABB must be floor, including boundary contact.
                for (var y = (int) Math.Floor(bottom); y <= (int) Math.Floor(top); y++)
                for (var x = (int) Math.Floor(left); x <= (int) Math.Floor(right); x++)
                {
                    if (work.FloorProbes >= work.MaximumFloorProbes || work.SourceWork?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                    {
                        issue = "RoomFloorProbeBudget";
                        return false;
                    }
                    work.FloorProbes++;
                    if (!floor.Contains(new Vector2i(x, y)))
                        return true;
                }
                foreach (var obstacle in scene)
                {
                    if (conditionalDoors != null && conditionalDoors.TryGetValue(obstacle.Owner, out var approach) &&
                        approach.CanPass(from, to))
                        continue;
                    if (!Pair(shape, pose, translation, obstacle, work, out var overlaps, out issue))
                        return false;
                    if (overlaps)
                        return true;
                }
            }
            clear = true;
            return true;
        }
        KsProcgenRoomFixtureReport Success()
        {
            if (!capturePaths)
                return work.Report("RoomFixedActorCardinalClearance", observed: true, reached: terminals);
            var paths = new List<IReadOnlyList<Vector2i>>();
            var steps = 0;
            foreach (var terminal in terminals.Distinct())
            {
                var path = new List<Vector2i> { terminal };
                var cursor = terminal;
                while (cursor != root)
                {
                    if (steps >= maximumWitnessSteps || work.SourceWork?.Spend(KsProcgenSourceWorkKind.WitnessSteps) == false)
                        return work.Report("RoomAccessWitnessBudget") with { WitnessSteps = steps };
                    steps++;
                    cursor = parents[cursor];
                    path.Add(cursor);
                }
                path.Reverse();
                paths.Add(Array.AsReadOnly(path.ToArray()));
            }
            return work.Report("RoomFixedActorCardinalClearance", observed: true, reached: terminals) with
            { WitnessSteps = steps, CardinalPaths = Array.AsReadOnly(paths.ToArray()) };
        }

        if (!Clear(root, root, out var rootClear))
            return work.Report(issue!);
        if (!rootClear)
            return work.Report("RoomActorRootBlocked");
        visits.Add(root);
        queue.Enqueue(root);
        var directions = new Vector2i[] { new(0, -1), new(-1, 0), new(1, 0), new(0, 1) };
        while (queue.TryDequeue(out var cell))
        {
            if (work.ExpandedCells >= work.MaximumExpandedCells || work.SourceWork?.Spend(KsProcgenSourceWorkKind.NativeExpandedCells) == false)
                return work.Report("RoomAccessExpandedBudget");
            work.ExpandedCells++;
            if (forbiddenTerminals?.Contains(cell) == true)
                return work.Report("RoomForbiddenNetworkJoin") with { ForbiddenNetworkRoot = cell };
            desired.Remove(cell);
            if (desired.Count == 0 && forbiddenTerminals == null)
                return Success();
            foreach (var direction in directions)
            {
                var next = cell + direction;
                if (!floor.Contains(next) || visits.Contains(next) || permittedStep != null && !permittedStep(cell, next))
                    continue;
                if (!edgeCache.TryGetValue((cell, next), out var clear))
                {
                    if (!Clear(cell, next, out clear))
                        return work.Report(issue!);
                    edgeCache[(cell, next)] = edgeCache[(next, cell)] = clear;
                }
                if (!clear)
                    continue;
                visits.Add(next);
                if (capturePaths) parents.Add(next, cell);
                queue.Enqueue(next);
            }
        }
        // Partial connectivity is never returned as a successful access witness.
        return desired.Count == 0 ? Success() : work.Report("RoomActorTerminalsDisconnected");
    }

    private bool TryScene(SceneView? view, Work work, out List<Shape> scene, out string? issue)
    {
        scene = new();
        issue = null;
        if (view?.Stage is not { } stage || stage.InitializationPhase != KsProcgenStageInitializationPhase.Initialized ||
            !_ownership.Owns(stage))
        {
            issue = "InvalidInitializedRoomScene";
            return false;
        }
        List<EntityUid> members;
        int scannedEntities;
        if (stage is KsProcgenOwnedStage owned)
        {
            issue = _ownedStages.InspectScene(owned, work.MaximumScannedEntities - work.ScannedEntities,
                out members, out scannedEntities);
            issue = issue switch
            {
                null => null,
                "OwnedStageEntityScanBudget" => "RoomEntityScanBudget",
                "OwnedStageSceneForeignEntity" => "RoomSceneForeignEntity",
                "OwnedStageSceneMembershipDrift" => "RoomSceneMembershipDrift",
                _ => "InvalidInitializedRoomScene",
            };
        }
        else if (stage is KsProcgenSourceStage source)
        {
            issue = _sourceStages.InspectScene(source, work.MaximumScannedEntities - work.ScannedEntities,
                work.MaximumReferenceReadbackWork - work.ReferenceReadbackWork, out members, out scannedEntities, out var referenceWork);
            work.ReferenceReadbackWork += referenceWork;
            issue = issue switch
            {
                null => null,
                "SourceStageEntityScanBudget" => "RoomEntityScanBudget",
                "SourceStageSceneForeignEntity" => "RoomSceneForeignEntity",
                "SourceStageSceneMembershipDrift" => "RoomSceneMembershipDrift",
                _ when issue?.EndsWith("Budget", StringComparison.Ordinal) == true => issue,
                _ => "InvalidInitializedRoomScene",
            };
        }
        else if (stage is KsProcgenHybridStage hybrid)
        {
            issue = _hybridStages.InspectScene(hybrid, work.MaximumScannedEntities - work.ScannedEntities,
                work.MaximumReferenceReadbackWork - work.ReferenceReadbackWork, out members, out scannedEntities, out var referenceWork);
            work.ReferenceReadbackWork += referenceWork;
            if (issue != null && !issue.EndsWith("Budget", StringComparison.Ordinal)) issue = "InvalidInitializedHybridScene";
        }
        else if (stage is KsProcgenAssemblyStage assembly && _stages.Verify(assembly))
            issue = _ownership.InspectMapMembers(stage, work.MaximumScannedEntities - work.ScannedEntities,
                "Room", out members, out scannedEntities);
        else
        {
            issue = "InvalidInitializedRoomScene";
            return false;
        }
        work.ScannedEntities += scannedEntities;
        if (issue != null) return false;
        foreach (var uid in members)
        {
            if (uid == stage.MapUid || uid == view.GridUid || _containers.TryGetContainingContainer(uid, out _))
                continue;
            if (!TryComp(uid, out MetaDataComponent? metadata) ||
                metadata.EntityLifeStage != EntityLifeStage.MapInitialized || EntityManager.IsQueuedForDeletion(uid))
            {
                issue = "RoomSceneLifecycleDrift";
                return false;
            }
            if (!AddShapes(uid, scene, out issue))
                return false;
        }
        return true;
    }

    private bool AddShapes(EntityUid uid, List<Shape> shapes, out string? issue, Transform? poseOverride = null)
    {
        issue = null;
        if (!TryComp<PhysicsComponent>(uid, out var body) || !body.CanCollide)
            return true;
        if (!TryComp<FixturesComponent>(uid, out var fixtures))
            return true;
        if (fixtures.Fixtures.Count > 64)
        {
            issue = "RoomFixtureCountBudget";
            return false;
        }
        var pose = poseOverride ?? _physics.GetPhysicsTransform(uid);
        foreach (var fixture in fixtures.Fixtures.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value))
        {
            if (!fixture.Hard)
                continue;
            if (shapes.Count >= 256)
            {
                issue = "RoomFixtureCountBudget";
                return false;
            }
            if (fixture.Shape.ChildCount != 1 || !KsProcgenConvexShapeOverlap.TryCheck(fixture.Shape, pose,
                    fixture.Shape, pose, out _, out _))
            {
                issue = "UnsupportedRoomFixtureShape";
                return false;
            }
            shapes.Add(new(uid, fixture.Shape, pose, fixture.CollisionLayer, fixture.CollisionMask));
        }
        return true;
    }

    private static bool Pair(Shape actor, Transform pose, Vector2 translation, Shape obstacle, Work work,
        out bool overlaps, out string? issue)
    {
        overlaps = false;
        issue = null;
        if (work.FixturePairs >= work.MaximumFixturePairs || work.SourceWork?.Spend(KsProcgenSourceWorkKind.FixturePairs) == false)
        {
            issue = "RoomFixturePairBudget";
            return false;
        }
        work.FixturePairs++;
        // Engine fixture filtering accepts either direction's mask/layer match.
        if ((actor.Mask & obstacle.Layer) == 0 && (obstacle.Mask & actor.Layer) == 0)
            return true;
        return KsProcgenConvexShapeOverlap.TrySweep(actor.Geometry, pose, translation,
            obstacle.Geometry, obstacle.Pose, out overlaps, out issue);
    }

    private static bool ValidBudget(Work work) => work.MaximumFixturePairs is >= 0 and <= 65_536 &&
        work.MaximumReferenceReadbackWork is >= 0 and <= 4_194_304 &&
        work.MaximumScannedEntities is >= 1 and <= 131_072 && work.MaximumExpandedCells is >= 0 and <= 65_536 &&
        work.MaximumFloorProbes is >= 0 and <= 65_536;

    private sealed class Work(int maximumFixturePairs, int maximumScannedEntities,
        int maximumExpandedCells, int maximumFloorProbes,
        int maximumReferenceReadbackWork = KsProcgenReferenceReadbackWork.DefaultMaximum, KsProcgenSourceWorkLedger? sourceWork = null)
    {
        public KsProcgenSourceWorkLedger? SourceWork = sourceWork;
        public int MaximumReferenceReadbackWork = maximumReferenceReadbackWork;
        public int ReferenceReadbackWork;
        public int MaximumFixturePairs = maximumFixturePairs;
        public int MaximumScannedEntities = maximumScannedEntities;
        public int MaximumExpandedCells = maximumExpandedCells;
        public int MaximumFloorProbes = maximumFloorProbes;
        public int ScannedEntities;
        public int FixturePairs;
        public int ExpandedCells;
        public int FloorProbes;

        public KsProcgenRoomFixtureReport Report(string reason, bool observed = false,
            IReadOnlyList<Vector2i>? reached = null) => new(observed ? KsProcgenRoomFixtureStatus.Observed :
            reason.StartsWith("Invalid", StringComparison.Ordinal) ? KsProcgenRoomFixtureStatus.InvalidInput :
            reason.EndsWith("Budget", StringComparison.Ordinal) ? KsProcgenRoomFixtureStatus.BudgetExceeded :
            reason.StartsWith("Unsupported", StringComparison.Ordinal) ? KsProcgenRoomFixtureStatus.UnsupportedContent :
            KsProcgenRoomFixtureStatus.Rejected, reason, ScannedEntities, FixturePairs, ExpandedCells, FloorProbes,
            (reached ?? Array.Empty<Vector2i>()).ToImmutableArray()) { ReferenceReadbackWork = this.ReferenceReadbackWork };
    }
}
