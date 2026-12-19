// KS14: added in this fork
using System.Numerics;
using Content.Server._KS14.NPC.Pushing;
using Content.Shared._KS14.NPC.Pathfinding;
using Content.Shared.Doors.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    [Dependency] private NpcPushSystem _npcPushSystem = default!;
    [Dependency] private EntityQuery<VehicleComponent> _vehicleQuery = default!;

    /// <summary>
    /// What crossing a tile blocked only by things that can be pushed out of the way costs, on top of walking it, for a
    /// path that may push (<see cref="PathFlags.Pushing"/>): about as far again as is worth walking round instead. A shove
    /// is on a cooldown and often fails, so clearing the way takes a few seconds.
    /// </summary>
    private const float PushCost = 8f;

    /// <summary>
    /// The loose bodies in the chunks being rebuilt that anyone could push out of the way. Filled by
    /// <see cref="CollectPushableBodies"/> on the main thread, and only read while the chunks are built, in parallel:
    /// asking means raising an event, which is not safe off the main thread.
    /// </summary>
    private readonly HashSet<EntityUid> _pushableBodies = new();

    private readonly HashSet<EntityUid> _pushableCandidates = new();

    /// <summary>
    /// Asks, for every loose body in <paramref name="chunks"/> that matters to pathfinding, whether anyone could push it
    /// out of the way (<see cref="NpcPushSystem.IsPushable"/>), ahead of building them. See <see cref="_pushableBodies"/>.
    /// </summary>
    private void CollectPushableBodies(Entity<MapGridComponent> grid, GridPathfindingChunk[] chunks)
    {
        _pushableBodies.Clear();

        foreach (var chunk in chunks)
        {
            var origin = new Vector2(chunk.Origin.X, chunk.Origin.Y) * ChunkSize;
            _pushableCandidates.Clear();
            _lookup.GetLocalEntitiesIntersecting(grid.Owner, new Box2(origin, origin + ChunkSizeVec), _pushableCandidates, flags: LookupFlags.Dynamic);

            foreach (var candidateUid in _pushableCandidates)
            {
                if (_fixturesQuery.TryGetComponent(candidateUid, out var fixturesComponent) &&
                    IsBodyRelevant(fixturesComponent) &&
                    _npcPushSystem.IsPushable(candidateUid, pusherUid: null))
                {
                    _pushableBodies.Add(candidateUid);
                }
            }
        }
    }

    /// <summary>
    /// What an entity on a tile adds to every point of the tile it collides with. Worked out once per tile, where it was
    /// worked out again for each of the tile's <see cref="SharedPathfindingSystem.SubStep"/> squared points: only
    /// whether the entity covers a point differs from point to point.
    /// </summary>
    private readonly record struct TileEntity(
        FixturesComponent Fixtures,
        Transform LocalTransform,
        PathfindingBreadcrumbFlag Flags,
        bool BlockedBesidesDoors,
        float Damage,
        bool Pushable,
        bool MissesEveryPoint);

    /// <summary>
    /// Whether no hard fixture of an entity reaches any of its tile's points. The points are a quarter of a tile apart,
    /// so anything narrower than that, centred on its tile, fits between them: a snowy tree or a conifer is a fifth of
    /// a tile wide. The navmesh then took the tile for open floor, paths ran straight through the trunk, and NPCs walked
    /// into it and stuck. Such an entity is tested against each point's cell, the quarter of a tile around it, rather
    /// than the point itself, and so blocks the points around it; <see cref="BlockNarrowGaps"/> then blocks the rest of
    /// the tile if what is left beside it is too narrow for a mob. Anything wider is tested by point as before.
    /// </summary>
    private static bool FitsBetweenPoints(FixturesComponent fixturesComponent, Vector2i tilePos)
    {
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            foreach (var proxy in fixture.Proxies)
            {
                if (HasPointWithin(proxy.AABB.Left, proxy.AABB.Right, tilePos.X) &&
                    HasPointWithin(proxy.AABB.Bottom, proxy.AABB.Top, tilePos.Y))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether any of a tile's points along one axis, at <paramref name="tileOrigin"/> plus an odd number of eighths,
    /// lies within <paramref name="min"/> to <paramref name="max"/>.
    /// </summary>
    private static bool HasPointWithin(float min, float max, int tileOrigin)
    {
        var first = tileOrigin + StepOffset;
        var index = Math.Clamp((int)MathF.Ceiling((min - first) * SubStep), 0, SubStep - 1);
        var point = first + (float)index / SubStep;
        return point >= min && point <= max;
    }

    /// <summary>
    /// Whether <paramref name="bounds"/> overlaps the cell around a point, the square a <see cref="SharedPathfindingSystem.SubStep"/>th
    /// of a tile across centred on it, by more than touching it.
    /// </summary>
    private static bool OverlapsPointCell(Box2 bounds, Vector2 point)
    {
        return bounds.Left < point.X + StepOffset && bounds.Right > point.X - StepOffset &&
               bounds.Bottom < point.Y + StepOffset && bounds.Top > point.Y - StepOffset;
    }

    /// <summary>
    /// How many points across, of a tile's <see cref="SharedPathfindingSystem.SubStep"/>, a mob needs to get through:
    /// three quarters of a tile, for a mob about 0.7 tiles across.
    /// </summary>
    private const int MobWidthInPoints = 3;

    /// <summary>
    /// Blocks the rest of a tile that something only partly blocks, if what it leaves free is too narrow for a mob. A
    /// closet - half a tile wide, and loose, so pushed about - a little off the middle of its tile leaves half a tile
    /// beside it, which the navmesh kept as floor: paths ran past the closet there, where no mob fits, and NPCs walked
    /// into it, stuck, until they gave up. (Centred, it leaves a quarter of a tile either side, too thin for the navmesh
    /// to link to the next tile anyway.) A tile is left as it is if any <see cref="MobWidthInPoints"/> square of its
    /// points is free, as a thin window along one edge leaves it; and if what blocks it is a door, which steering opens
    /// or forces on its own terms. Only within the tile: a gap made by things on two tiles next to each other is not seen,
    /// nor the part of something that reaches into the next tile, as only the tile its centre is on counts it (a loose
    /// vehicle counts on every tile it covers: see <see cref="KsReachesOtherTiles"/>).
    /// </summary>
    private static void BlockNarrowGaps(PathfindingBreadcrumb[,] points, int tileX, int tileY)
    {
        var originX = tileX * SubStep;
        var originY = tileY * SubStep;
        var blocker = new PathfindingData(PathfindingBreadcrumbFlag.None, 0, 0, 0f);
        var anyBlocked = false;
        var anyFree = false;
        var allPushable = true;

        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep; y++)
            {
                var data = points[originX + x, originY + y].Data;
                if (!IsBlocked(data))
                {
                    anyFree = true;
                    continue;
                }

                if ((data.Flags & PathfindingBreadcrumbFlag.Door) != 0x0)
                    return;

                anyBlocked = true;
                allPushable &= (data.Flags & PathfindingBreadcrumbFlag.Pushable) != 0x0;
                blocker.Flags |= data.Flags;
                blocker.CollisionLayer |= data.CollisionLayer;
                blocker.CollisionMask |= data.CollisionMask;
                blocker.Damage = MathF.Max(blocker.Damage, data.Damage);
            }
        }

        if (!anyBlocked || !anyFree)
            return;

        for (var x = 0; x + MobWidthInPoints <= SubStep; x++)
        {
            for (var y = 0; y + MobWidthInPoints <= SubStep; y++)
            {
                if (IsFreeSquare(points, originX + x, originY + y))
                    return;
            }
        }

        // Pushing the closet aside clears the tile only if nothing fixed is blocking any of it too.
        if (!allPushable)
            blocker.Flags &= ~PathfindingBreadcrumbFlag.Pushable;

        // One poly for the whole tile, rather than one for what was blocked and more for what was too narrow.
        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep; y++)
            {
                points[originX + x, originY + y].Data = blocker;
            }
        }
    }

    private static bool IsBlocked(PathfindingData data)
    {
        return data.CollisionLayer != 0 || data.CollisionMask != 0;
    }

    private static bool IsFreeSquare(PathfindingBreadcrumb[,] points, int cornerX, int cornerY)
    {
        for (var x = 0; x < MobWidthInPoints; x++)
        {
            for (var y = 0; y < MobWidthInPoints; y++)
            {
                if (IsBlocked(points[cornerX + x, cornerY + y].Data))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// How far, in tiles, a hard fixture reaches past the tile its entity's centre is on before the entity counts on the
    /// tiles it reaches into too: a quarter of a tile, so a door's frame or a table's lip never does, and a wreck three
    /// tiles long does.
    /// </summary>
    public const float FootprintReachThreshold = 0.25f;

    [Dependency] private EntityQuery<KsNavmeshOwnTileOnlyComponent> _ownTileOnlyQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<InputMoverComponent> _inputMoverQuery = default!;
    [Dependency] private EntityQuery<ActiveNPCComponent> _activeNpcQuery = default!;

    /// <summary>
    /// Whether an entity counts on the tiles it reaches into besides the one its centre is on: a loose vehicle does, so a
    /// parked crew vehicle, three tiles long, blocks all three, where it used to block only the middle one and paths ran
    /// through both ends. So does any other body, anchored or loose, whose hard fixtures reach more than
    /// <see cref="FootprintReachThreshold"/> past the edge of a tile centred on it (a vehicle wreck): worked out from its fixtures, so a new
    /// big thing needs nothing marking. The point test decides which of a tile's points it covers. Not a mob, since a big
    /// NPC (a tank, its turret welded on) would wall itself in, its own body blocking every tile its path starts on, and
    /// not something marked <see cref="KsNavmeshOwnTileOnlyComponent"/>.
    /// </summary>
    private bool KsReachesOtherTiles(EntityUid uid, TransformComponent transformComponent)
    {
        if (!transformComponent.Anchored && _vehicleQuery.HasComponent(uid))
            return true;

        if (_ownTileOnlyQuery.HasComponent(uid) ||
            _mobStateQuery.HasComponent(uid) ||
            _inputMoverQuery.HasComponent(uid) ||
            _activeNpcQuery.HasComponent(uid) ||
            !_fixturesQuery.TryGetComponent(uid, out var fixturesComponent) ||
            !_mapGridQuery.TryGetComponent(transformComponent.ParentUid, out var mapGridComponent))
        {
            return false;
        }

        // How far the fixtures reach from the entity's own position, not past the tile it is on, so a closet that stands
        //      off-centre on its tile does not count for reaching over the edge: only a body bigger than a tile does.
        var reach = mapGridComponent.TileSize * (0.5f + FootprintReachThreshold);
        var localTransform = new Transform(transformComponent.LocalPosition, transformComponent.LocalRotation);
        var position = transformComponent.LocalPosition;

        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            for (var childIndex = 0; childIndex < fixture.Shape.ChildCount; childIndex++)
            {
                var box = fixture.Shape.ComputeAABB(localTransform, childIndex);

                if (position.X - box.Left > reach ||
                    box.Right - position.X > reach ||
                    position.Y - box.Bottom > reach ||
                    box.Top - position.Y > reach)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the navmesh counts an entity on tiles besides its own, and did not before the footprint rule (that is, it
    /// is no loose vehicle): the entities the rule changed. For the test that guards the station maps.
    /// </summary>
    public bool KsNewlyReachesOtherTiles(EntityUid uid)
    {
        if (!_fixturesQuery.TryGetComponent(uid, out var fixturesComponent) ||
            !IsBodyRelevant(fixturesComponent) ||
            !TryComp(uid, out TransformComponent? transformComponent))
        {
            return false;
        }

        return !(!transformComponent.Anchored && _vehicleQuery.HasComponent(uid)) &&
            KsReachesOtherTiles(uid, transformComponent);
    }

    private TileEntity GetTileEntity(EntityUid uid, FixturesComponent fixturesComponent, TransformComponent transformComponent, Vector2i tilePos)
    {
        var flags = PathfindingBreadcrumbFlag.None;

        // Flag only readers that actually restrict. An airlock's own reader is empty and defers to its door electronics
        //      board, which decides - unless the door's own reader is switched off (access wire cut), which lets anyone
        //      through whatever the board says. An emag clears the board's lists instead, and emergency access lets
        //      everyone through. All of them rebuild the chunk: see PathfindingSystem.Klovn.Access.cs
        if (_accessReaderQuery.TryGetComponent(uid, out var ownAccessReaderComponent) &&
            ownAccessReaderComponent.Enabled &&
            !(_airlockQuery.TryGetComponent(uid, out var airlockComponent) && airlockComponent.EmergencyAccess) &&
            _accessReaderSystem.GetMainAccessReader(uid, out var mainAccessReader) &&
            mainAccessReader.Value.Comp.Enabled &&
            (mainAccessReader.Value.Comp.AccessKeys.Count > 0 || mainAccessReader.Value.Comp.AccessLists.Count > 0))
        {
            flags |= PathfindingBreadcrumbFlag.Access;
        }

        // Something anchored and solid here that is not a door - a window under its shutters, a grille - so opening every
        //      door here still leaves no way through.
        var isDoor = _doorQuery.TryGetComponent(uid, out var doorComponent);
        var blockedBesidesDoors = !isDoor && transformComponent.Anchored;

        if (isDoor)
        {
            flags |= PathfindingBreadcrumbFlag.Door;

            // Doors nobody can get through: bolted shut. Not one bolted on its way open - an access breaker drops the
            //      bolts as the door starts opening, while it is still solid, and a rebuild then walled off the way an
            //      NPC had just forced, sending it off the other way until the door had opened and the next rebuild.
            if (_doorBoltQuery.TryGetComponent(uid, out var doorBoltComponent) && doorBoltComponent.BoltsDown &&
                doorComponent!.State is not (DoorState.Emagging or DoorState.Opening or DoorState.Open))
                flags |= PathfindingBreadcrumbFlag.Bolted;

            if (doorComponent!.State == DoorState.Welded)
                flags |= PathfindingBreadcrumbFlag.Welded;

            // Doors that open from their button and never by hand: shutters, and blast doors, which cannot be pried either.
            if (!doorComponent.ClickOpen && !doorComponent.BumpOpen)
                flags |= doorComponent.CanPry ? PathfindingBreadcrumbFlag.PryOnly : PathfindingBreadcrumbFlag.Sealed;
        }

        // Not a crew vehicle's hull, climbable to ride on: climber NPCs go round it, as everyone else does.
        if (_climbableQuery.HasComponent(uid) && !_vehicleQuery.HasComponent(uid))
            flags |= PathfindingBreadcrumbFlag.Climb;

        // Shatters under one of a person's weight that climbs onto it: a plain glass table, not a reinforced or plasma one,
        //      which take more than that (GlassTableComponent.MassLimit). The mesh is shared, so it goes by a person, the
        //      climber NPCs there are. See PathFlags.ClimbingBreakables.
        if (_glassTableQuery.TryGetComponent(uid, out var glassTableComponent) && glassTableComponent.MassLimit < ClimberMass)
            flags |= PathfindingBreadcrumbFlag.ClimbBreaks;

        // Nothing to smash through for a vehicle, whatever it would take to wreck it: smashing NPCs leave vehicles alone and
        //      go round, as any other NPC does.
        var damage = !_vehicleQuery.HasComponent(uid) &&
            _destructibleQuery.TryGetComponent(uid, out var destructibleComponent)
            ? _destructible.DestroyedAt(uid, destructibleComponent).Float()
            : 0f;

        // Loose, and nothing says it cannot be pushed: see NpcPushSystem. Doors are anchored, so never are. Asked ahead,
        //      on the main thread: see CollectPushableBodies.
        var pushable = !transformComponent.Anchored && _pushableBodies.Contains(uid);

        // Only on its own tile is something thin tested against the points' cells: on a tile it only reaches into, it
        //      covers the points it covers, and missing them all is covering none.
        var ownTile = _maps.LocalToTile(transformComponent.ParentUid, _mapGridQuery.GetComponent(transformComponent.ParentUid), transformComponent.Coordinates) == tilePos;

        return new TileEntity(fixturesComponent,
            new Transform(transformComponent.LocalPosition, transformComponent.LocalRotation),
            flags,
            blockedBesidesDoors,
            damage,
            pushable,
            ownTile && FitsBetweenPoints(fixturesComponent, tilePos));
    }
}
