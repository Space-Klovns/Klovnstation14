using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Grows Flood structures, and decides where they fit.
/// </summary>
public abstract partial class KsSharedFloodBuildingSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsSharedFloodSporeTrapSystem _sporeTrapSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<KsFloodBiomassComponent> _biomassQuery = default!;
    [Dependency] private EntityQuery<KsFloodCarpetComponent> _carpetQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;

    private static readonly LocId BadFloor = "ks-flood-refused-floor";
    private static readonly LocId Crowded = "ks-flood-refused-crowded";
    private static readonly LocId Occupied = "ks-flood-refused-occupied";

    /// <summary>
    /// Offsets to the tiles that carpet spreads to from one tile.
    /// </summary>
    public static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>
    /// Whether an entity anchored to a tile keeps Flood structures off it.
    /// </summary>
    public virtual bool BlocksGrowth(EntityUid uid)
    {
        return _doorQuery.HasComp(uid) ||
               _physicsQuery.TryComp(uid, out var physicsComponent) && physicsComponent.CanCollide &&
               (physicsComponent.CollisionLayer & (int)CollisionGroup.Impassable) != 0;
    }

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
        => TryBuild(sourceUid, prototype, offset, out builtUid, out _);

    private bool TryBuild(
        EntityUid sourceUid,
        EntProtoId prototype,
        Vector2i offset,
        [NotNullWhen(true)] out EntityUid? builtUid,
        [NotNullWhen(false)] out LocId? refusal)
    {
        builtUid = null;
        refusal = BadFloor;
        var transformComponent = Transform(sourceUid);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates) + offset;
        refusal = GetBuildRefusal((gridUid, gridComponent), tile, prototype, out var needsCarpet);
        if (refusal != null)
            return false;

        // Like mime walls, these anchored entities must be recreated on re-prediction. The engine removes the local
        // copies on reconciliation.
        var center = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        if (needsCarpet)
            PredictedSpawnAtPosition(KsSharedFloodCarpetSystem.CarpetPrototype, center);

        builtUid = PredictedSpawnAtPosition(prototype, center);
        return true;
    }

    /// <summary>
    /// Why a structure does not fit on a tile, or null if it does.
    /// </summary>
    private LocId? GetBuildRefusal(Entity<MapGridComponent> grid, Vector2i tile, EntProtoId prototype, out bool needsCarpet)
    {
        needsCarpet = false;
        if (!_mapSystem.TryGetTileRef(grid, grid.Comp, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            _turfSystem.IsSpace(tileRef))
            return BadFloor;

        var entityPrototype = ProtoMan.Index(prototype);
        if (entityPrototype.TryComp<KsFloodSporeTrapComponent>(out var sporeTrapComponent, Factory) &&
            _sporeTrapSystem.IsCrowded(grid, tile, sporeTrapComponent))
            return Crowded;

        var isCarpet = entityPrototype.HasComp<KsFloodCarpetComponent>(Factory);
        needsCarpet = !isCarpet;
        foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, grid.Comp, tile))
        {
            if (BlocksGrowth(anchoredUid))
                return Occupied;

            if (!_biomassQuery.HasComp(anchoredUid))
                continue;

            if (isCarpet || !_carpetQuery.HasComp(anchoredUid))
                return Occupied;

            needsCarpet = false;
        }

        return null;
    }

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnBuildAction(EntityUid uid, KsFloodBuilderComponent component, KsFloodBuildActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !_formSystem.TryUseAbility(uid, out var originUid))
            return;

        // A refused structure costs nothing, so the carpet around it is not laid on its own.
        if (!TryBuild(originUid, args.Prototype.Id, default, out _, out var refusal))
        {
            _formSystem.Refuse(uid, KsPopupMessage.Create(refusal.Value));
            return;
        }

        args.Handled = true;
        if (args.CarpetAround)
        {
            foreach (var offset in Neighbours)
                TryBuild(originUid, KsSharedFloodCarpetSystem.CarpetPrototype, offset);
        }

        StartRecovery((uid, component));
    }

    /// <summary>
    /// Locks every build action for a moment, on both peers. Never shortens a cooldown that is already longer.
    /// </summary>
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
