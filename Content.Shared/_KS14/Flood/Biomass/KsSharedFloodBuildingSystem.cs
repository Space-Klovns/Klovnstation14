using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Grows Flood structures, and decides where they fit.
/// </summary>
public abstract partial class KsSharedFloodBuildingSystem : EntitySystem
{
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsSharedFloodSporeTrapSystem _sporeTrapSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<FirelockComponent> _firelockQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<KsFloodBiomassComponent> _biomassQuery = default!;
    [Dependency] private EntityQuery<KsFloodCarpetComponent> _carpetQuery = default!;
    [Dependency] private EntityQuery<KsFloodPermeableComponent> _permeableQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private static readonly LocId BadFloor = "ks-flood-refused-floor";
    private static readonly LocId Crowded = "ks-flood-refused-crowded";
    private static readonly LocId TrapTooClose = "ks-flood-refused-trap-close";
    private static readonly LocId Occupied = "ks-flood-refused-occupied";
    private static readonly LocId MobInTheWay = "ks-flood-refused-mob";
    private static readonly LocId TooFar = "ks-flood-refused-far";
    private static readonly LocId OutOfReach = "ks-flood-refused-reach";

    /// <summary>
    /// How much of a tile something along its edge can fill and still leave room for carpet.
    /// </summary>
    private const float MaxBarrierThickness = 0.5f;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();

    /// <summary>
    /// Whether an entity anchored to a tile keeps carpet off it.
    /// </summary>
    /// <remarks>
    /// A pane along one edge leaves the tile open, and is asked about with <see cref="HasBarrierBetween"/> instead.
    /// </remarks>
    public bool BlocksCarpet(EntityUid uid)
    {
        if (_permeableQuery.HasComp(uid) || IsThinBarrier(uid, out _))
            return false;

        // Unlike other doors, a firelock stands open until something is wrong.
        return _firelockQuery.HasComp(uid) ? CanCollide(uid) : BlocksStructures(uid);
    }

    /// <summary>
    /// Whether an entity anchored to a tile keeps every Flood structure but carpet off it.
    /// </summary>
    private bool BlocksStructures(EntityUid uid)
    {
        return _doorQuery.HasComp(uid) ||
               GetAirtightSides(uid) != AtmosDirection.Invalid ||
               _physicsQuery.TryComp(uid, out var physicsComponent) && physicsComponent.CanCollide &&
               (physicsComponent.CollisionLayer & (int)CollisionGroup.Impassable) != 0;
    }

    /// <summary>
    /// The sides an entity is airtight on while it is shut, before its rotation. Invalid if it is not airtight.
    /// </summary>
    protected abstract AtmosDirection GetAirtightSides(EntityUid uid);

    /// <summary>
    /// Whether a thin window, windoor or the like stands on the edge between two neighbouring tiles, so that carpet
    /// cannot cross it.
    /// </summary>
    public bool HasBarrierBetween(Entity<MapGridComponent> grid, Vector2i tile, Vector2i neighbour)
        => HasBarrierTowards(grid, tile, neighbour - tile) || HasBarrierTowards(grid, neighbour, tile - neighbour);

    private bool HasBarrierTowards(Entity<MapGridComponent> grid, Vector2i tile, Vector2i offset)
    {
        foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, grid.Comp, tile))
        {
            if (IsThinBarrier(anchoredUid, out var side) &&
                (side.ToAngle() + Transform(anchoredUid).LocalRotation).GetCardinalDir().ToIntVec() == offset &&
                (!_firelockQuery.HasComp(anchoredUid) || CanCollide(anchoredUid)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Whether an entity is a pane along one side of its tile, leaving the rest of the tile open.
    /// </summary>
    /// <param name="uid">The entity.</param>
    /// <param name="side">Which side, before its rotation.</param>
    private bool IsThinBarrier(EntityUid uid, out AtmosDirection side)
    {
        side = GetAirtightSides(uid);
        if (side is not (AtmosDirection.North or AtmosDirection.South or AtmosDirection.East or AtmosDirection.West) ||
            !_fixturesQuery.TryComp(uid, out var fixturesComponent))
            return false;

        // A docking airlock is airtight on one side too, but fills its tile.
        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            var bounds = fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0);
            if (MathF.Min(bounds.Width, bounds.Height) > MaxBarrierThickness)
                return false;
        }

        return true;
    }

    private bool CanCollide(EntityUid uid)
        => _physicsQuery.TryComp(uid, out var physicsComponent) && physicsComponent.CanCollide;

    /// <summary>
    /// Whether the hive has reached an infestation stage, as far as a builder's peer knows.
    /// </summary>
    public abstract bool HasReachedStage(EntityUid builderUid, int stage);

    /// <inheritdoc cref="TryBuild(EntityUid, EntProtoId, Vector2i, out EntityUid?)"/>
    public bool TryBuild(EntityUid sourceUid, EntProtoId prototype, Vector2i offset = default)
        => TryBuild(sourceUid, prototype, offset, out _);

    /// <summary>
    /// Grows a structure if there is room for it, with carpet under it if the tile has none.
    /// </summary>
    /// <param name="sourceUid">The entity whose tile to build from.</param>
    /// <param name="prototype">The structure.</param>
    /// <param name="offset">Tiles from the source's own.</param>
    /// <param name="builtUid">The structure that was built.</param>
    public bool TryBuild(
        EntityUid sourceUid,
        EntProtoId prototype,
        Vector2i offset,
        [NotNullWhen(true)] out EntityUid? builtUid)
    {
        builtUid = null;
        var transformComponent = Transform(sourceUid);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates) + offset;
        var center = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        if (GetBuildRefusal((gridUid, gridComponent), center, prototype, out var needsCarpet) != null)
            return false;

        builtUid = Grow((gridUid, gridComponent), center, prototype, needsCarpet);
        return true;
    }

    /// <summary>
    /// Why a structure cannot grow at coordinates, or null if it can.
    /// </summary>
    /// <param name="grid">The grid to grow on.</param>
    /// <param name="coordinates">Where on the grid, relative to it.</param>
    /// <param name="prototype">The structure.</param>
    /// <param name="needsCarpet">Whether carpet has to be laid under it first.</param>
    private LocId? GetBuildRefusal(
        Entity<MapGridComponent> grid,
        EntityCoordinates coordinates,
        EntProtoId prototype,
        out bool needsCarpet)
    {
        needsCarpet = false;
        var tile = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, coordinates);
        if (!_tileSystem.TryGetSolidTile(grid, tile, out _))
            return BadFloor;

        var entityPrototype = ProtoMan.Index(prototype);
        var isCarpet = entityPrototype.HasComp<KsFloodCarpetComponent>(Factory);
        if (entityPrototype.TryComp<KsFloodSporeTrapComponent>(out var sporeTrapComponent, Factory))
        {
            if (_sporeTrapSystem.IsCrowded(grid, coordinates, sporeTrapComponent, out var onlyTooClose))
                return onlyTooClose ? TrapTooClose : Crowded;
        }
        // Carpet grows under a trap; anything else would grow into it.
        else if (!isCarpet && _sporeTrapSystem.HasTrapOnTile(grid, tile))
        {
            return Occupied;
        }

        needsCarpet = !isCarpet;
        foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, grid.Comp, tile))
        {
            if (isCarpet ? BlocksCarpet(anchoredUid) : BlocksStructures(anchoredUid))
                return Occupied;

            if (!_biomassQuery.HasComp(anchoredUid))
                continue;

            if (isCarpet || !_carpetQuery.HasComp(anchoredUid))
                return Occupied;

            needsCarpet = false;
        }

        return IsBlocking(entityPrototype) && HasMob(grid, tile) ? MobInTheWay : (LocId?)null;
    }

    /// <summary>
    /// Whether a structure would be in the way of anybody on its tile.
    /// </summary>
    private bool IsBlocking(EntityPrototype entityPrototype)
    {
        return entityPrototype.TryComp<FixturesComponent>(out var fixturesComponent, Factory) &&
               fixturesComponent.Fixtures.Values.Any(fixture => fixture.Hard);
    }

    /// <summary>
    /// Whether any mob, alive or dead, is on a tile.
    /// </summary>
    private bool HasMob(Entity<MapGridComponent> grid, Vector2i tile)
    {
        // Not filtered on collision: a sleeping corpse's differs between client and server.
        _mobs.Clear();
        _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, tile, _mobs, flags: LookupFlags.Uncontained, gridComp: grid.Comp);
        return _mobs.Count > 0;
    }

    /// <summary>
    /// Spawns a structure that has been found to fit, and the carpet it needs.
    /// </summary>
    private EntityUid Grow(Entity<MapGridComponent> grid, EntityCoordinates coordinates, EntProtoId prototype, bool needsCarpet)
    {
        // Like mime walls, these anchored entities must be recreated on re-prediction. The engine removes the local
        // copies on reconciliation.
        if (needsCarpet)
        {
            var tile = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, coordinates);
            PredictedSpawnAtPosition(KsSharedFloodCarpetSystem.CarpetPrototype, _mapSystem.GridTileToLocal(grid, grid.Comp, tile));
        }

        return PredictedSpawnAtPosition(prototype, coordinates);
    }

    /// <summary>
    /// Where a structure aimed at coordinates would grow.
    /// </summary>
    /// <param name="prototype">The structure.</param>
    /// <param name="target">Where it was aimed.</param>
    /// <param name="grid">The grid it would grow on.</param>
    /// <param name="spot">Its coordinates on that grid.</param>
    public bool TryGetBuildSpot(
        EntProtoId prototype,
        EntityCoordinates target,
        out Entity<MapGridComponent> grid,
        out EntityCoordinates spot)
    {
        grid = default;
        spot = default;
        if (_transformSystem.GetGrid(target) is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        grid = (gridUid, gridComponent);
        // A loose structure lies where it was aimed; everything else fills its tile.
        spot = ProtoMan.Index(prototype).TryComp<KsFloodLooseBiomassComponent>(out _, Factory)
            ? _transformSystem.WithEntityId(target, gridUid)
            : _mapSystem.GridTileToLocal(gridUid, gridComponent, _mapSystem.TileIndicesFor(gridUid, gridComponent, target));
        return true;
    }

    /// <summary>
    /// Why a builder cannot grow a structure where it aims, or null if it can.
    /// </summary>
    /// <param name="entity">The builder.</param>
    /// <param name="originUid">Where it builds from: itself, or the view it is using.</param>
    /// <param name="prototype">The structure.</param>
    /// <param name="target">Where it was aimed.</param>
    /// <param name="needsCarpet">Whether carpet has to be laid under it first.</param>
    /// <param name="grid">The grid it would grow on, if nothing refuses it.</param>
    /// <param name="spot">Its coordinates on that grid, if nothing refuses it.</param>
    public LocId? GetTargetRefusal(
        Entity<KsFloodBuilderComponent> entity,
        EntityUid originUid,
        EntProtoId prototype,
        EntityCoordinates target,
        out bool needsCarpet,
        out Entity<MapGridComponent> grid,
        out EntityCoordinates spot)
    {
        needsCarpet = false;
        grid = default;
        spot = default;
        // The client chose the target, so range comes before any tile is looked up.
        if (!target.IsValid(EntityManager) ||
            !_transformSystem.InRange(Transform(originUid).Coordinates, target, entity.Comp.Range))
            return TooFar;

        if (!TryGetBuildSpot(prototype, target, out grid, out spot))
            return BadFloor;

        if (GetBuildRefusal(grid, spot, prototype, out needsCarpet) is { } refusal)
            return refusal;

        // A view has no body for anything to stand between. Range was checked against the click, and the middle of the
        // clicked tile can lie most of a tile further off.
        return originUid == entity.Owner &&
               !_interactionSystem.InRangeUnobstructed(originUid, spot, range: entity.Comp.Range + 1f)
            ? OutOfReach
            : (LocId?)null;
    }

    /// <summary>
    /// Grows the structure an action asked for where it was aimed, if the builder can reach there and it fits.
    /// </summary>
    /// <param name="entity">The builder.</param>
    /// <param name="originUid">Where it builds from: itself, or the view it is using.</param>
    /// <param name="ev">The action.</param>
    /// <param name="refusal">Why nothing grew.</param>
    private bool TryBuildAtTarget(
        Entity<KsFloodBuilderComponent> entity,
        EntityUid originUid,
        KsFloodBuildActionEvent ev,
        [NotNullWhen(false)] out LocId? refusal)
    {
        refusal = GetTargetRefusal(entity, originUid, ev.Prototype.Id, ev.Target, out var needsCarpet, out var grid,
            out var spot);
        if (refusal != null)
            return false;

        var tile = _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, spot);
        Grow(grid, spot, ev.Prototype.Id, needsCarpet);
        // At the structure, not the builder: an overseer looks elsewhere than its body.
        _audioSystem.PlayPredicted(ev.Sound, spot, entity.Owner);
        if (ev.CarpetAround)
        {
            foreach (var offset in KsFloodTileSystem.Neighbours)
            {
                if (!HasBarrierBetween(grid, tile, tile + offset))
                    TryBuildCarpet(grid, tile + offset);
            }
        }

        return true;
    }

    private void TryBuildCarpet(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var center = _mapSystem.GridTileToLocal(grid, grid.Comp, tile);
        if (GetBuildRefusal(grid, center, KsSharedFloodCarpetSystem.CarpetPrototype, out var needsCarpet) == null)
            Grow(grid, center, KsSharedFloodCarpetSystem.CarpetPrototype, needsCarpet);
    }

    [SubscribeLocalEvent]
    private void OnBuildAction(Entity<KsFloodBuilderComponent> entity, ref KsFloodBuildActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.TryUseAbility(entity.Owner, out var originUid))
            return;

        if (!HasReachedStage(entity, args.MinimumStage))
        {
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-stage", ("stage", args.MinimumStage)));
            return;
        }

        // A refused structure costs nothing, so the carpet around it is not laid on its own.
        if (!TryBuildAtTarget(entity, originUid, args, out var refusal))
        {
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create(refusal.Value));
            return;
        }

        args.Handled = true;
        StartRecovery(entity);
    }

    /// <summary>
    /// Locks every build action for a moment, on both peers. Never shortens a cooldown that is already longer.
    /// </summary>
    /// <remarks>
    /// Performing an action replaces its own cooldown with its use delay afterwards, so the action just used is only
    /// locked for as long as that delay.
    /// </remarks>
    private void StartRecovery(Entity<KsFloodBuilderComponent> entity)
    {
        if (entity.Comp.Recovery <= TimeSpan.Zero)
            return;

        var until = _gameTiming.CurTime + entity.Comp.Recovery;
        foreach (var action in _actionsSystem.GetActions(entity))
        {
            if (_actionsSystem.GetEvent(action.Owner) is KsFloodBuildActionEvent &&
                !_actionsSystem.IsCooldownActive(action.Comp, until))
                _actionsSystem.SetCooldown((action, action), _gameTiming.CurTime, until);
        }
    }
}
