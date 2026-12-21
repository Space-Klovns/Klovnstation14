using Content.Shared.Actions;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;
using Content.Shared.Maps;
using Content.Shared.StepTrigger.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Physics;
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Flood;

/// <summary>
/// SharedActionsSystem checks ownership, action blockers and cooldowns, then
/// replays the same event on prediction. Only accepted actions consume a delay.
/// </summary>
public abstract partial class SharedKsFloodSystem : EntitySystem
{
    public const int PopulationCap = 30;
    [Dependency] protected SharedActionsSystem _actions = default!;
    [Dependency] protected SharedUserInterfaceSystem _hiveUi = default!;
    [Dependency] private SharedDoorSystem _doors = default!;
    [Dependency] protected MobStateSystem State = default!;
    [Dependency] protected SharedBuckleSystem Buckle = default!;
    [Dependency] protected SharedContainerSystem Containers = default!;
    [Dependency] protected SharedMapSystem MapSystem = default!;
    [Dependency] protected TurfSystem _turf = default!;

    protected static readonly EntProtoId Floor = "KsFloodFloor";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Door = "KsFloodDoor";
    private static readonly EntProtoId Membrane = "KsFloodMembrane";
    private static readonly EntProtoId Spores = "KsFloodSpores";

    protected static readonly Vector2i[] Neighbours = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [SubscribeLocalEvent]
    private void OnAbility(EntityUid uid, KsFloodFormComponent form, KsFloodActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !State.IsAlive(uid) ||
            EntityManager.IsQueuedForDeletion(uid) || Containers.IsEntityOrParentInContainer(uid))
            return;

        if (form.View is { } view && args.Ability != FloodAbility.View &&
            (TerminatingOrDeleted(view) || !OnCarpet(uid) || !OnCarpet(view)))
            return;

        var builder = form.Form == FloodForm.Constructor;
        var leader = form.Form == FloodForm.Overseer;
        args.Handled = args.Ability switch
        {
            FloodAbility.Hive => _hiveUi.TryToggleUi(uid, KsFloodUiKey.Hive, uid),
            FloodAbility.View when leader && CanToggleView(uid, form) => TryChangeHive(uid, args.Ability),
            FloodAbility.Floor when builder || leader => Build(form.View ?? uid, Floor),
            FloodAbility.Wall when builder => Build(uid, Wall),
            FloodAbility.Door when builder => Build(uid, Door),
            FloodAbility.Membrane when builder => Build(uid, Membrane),
            FloodAbility.Spores when builder => Build(uid, Spores),
            FloodAbility.Growth when leader => GrowNest(form.View ?? uid),
            FloodAbility.Stalker or FloodAbility.Vanguard when form.Form == FloodForm.Combat && OnCarpet(uid) => TryChangeHive(uid, args.Ability),
            FloodAbility.Constructor when form.Form == FloodForm.Combat => TryChangeHive(uid, args.Ability),
            FloodAbility.Carrier when builder || form.Form == FloodForm.Combat => TryChangeHive(uid, args.Ability),
            FloodAbility.Overseer when builder && !form.Silenced => TryChangeHive(uid, args.Ability),
            FloodAbility.Reanimate when form.Form == FloodForm.Infector && !Buckle.IsBuckled(uid) => TryChangeHive(uid, args.Ability),
            FloodAbility.Rupture when form.Form == FloodForm.Carrier => TryChangeHive(uid, args.Ability),
            FloodAbility.Infectors when builder || leader => TryChangeHive(uid, args.Ability),
            FloodAbility.Builders when leader => TryChangeHive(uid, args.Ability),
            _ => false,
        };

        if (args.Handled && builder && IsConstruction(args.Ability))
            StartBuildRecovery(uid);
    }

    private static bool IsConstruction(FloodAbility ability)
        => ability is FloodAbility.Floor or FloodAbility.Wall or FloodAbility.Membrane or FloodAbility.Door or FloodAbility.Spores;

    // Let the action system own cooldowns on both peers. A short lockout
    // across construction buttons must never shorten an existing delay.
    private void StartBuildRecovery(EntityUid uid)
    {
        var until = _clock.CurTime + TimeSpan.FromSeconds(2);
        foreach (var action in _actions.GetActions(uid))
        {
            if (_actions.GetEvent(action.Owner) is KsFloodActionEvent ev && IsConstruction(ev.Ability) &&
                !_actions.IsCooldownActive(action.Comp, until))
                _actions.SetCooldown((action, action), _clock.CurTime, until);
        }
    }

    public bool CanSeeGrowthTimer(EntityUid viewer)
        => HasComp<KsFloodFormComponent>(viewer) || HasComp<GhostComponent>(viewer);

    protected abstract bool TryChangeHive(EntityUid uid, FloodAbility ability);

    [SubscribeLocalEvent]
    private void OnStrap(Entity<KsFloodHostComponent> host, ref StrapAttemptEvent args)
    {
        if (args.Buckle.Owner != host.Comp.Infector)
            args.Cancelled = true;
    }

    // The melee HTN's first task when buckled is to unbuckle itself. A
    // latched infector must stay attached until resistance, death or cleanup.
    [SubscribeLocalEvent]
    private void OnUnstrap(Entity<KsFloodHostComponent> host, ref UnstrapAttemptEvent args)
    {
        if (args.Buckle.Owner == host.Comp.Infector)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnResist(EntityUid uid, KsFloodHostComponent host, KsFloodResistEvent args)
    {
        if (args.Handled || args.Performer != uid || !State.IsAlive(uid) ||
            !HasComp<StrapComponent>(uid) || !TryComp<BuckleComponent>(host.Infector, out var buckle) ||
            buckle.BuckledTo != uid)
            return;

        // Unbuckle already predicts movement and audio for the user. The
        // server's UnbuckledEvent handler clears the infection and its action.
        args.Handled = true;
        Buckle.Unbuckle(host.Infector, uid);
    }

    [SubscribeLocalEvent]
    private void OnSporeAttempt(Entity<KsBiomassComponent> ent, ref StepTriggerAttemptEvent args)
    {
        args.Continue |= ent.Comp.Spores && HasComp<HumanoidProfileComponent>(args.Tripper) &&
                         !HasComp<KsFloodFormComponent>(args.Tripper) && State.IsAlive(args.Tripper);
    }

    [SubscribeLocalEvent]
    private void OnOpen(EntityUid uid, KsBiomassComponent mass, BeforeDoorOpenedEvent args)
    {
        if (args.User is { } user && !HasComp<KsFloodFormComponent>(user))
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnDoorChanged(EntityUid uid, KsBiomassComponent mass, DoorStateChangedEvent args)
    {
        if (args.State == DoorState.Open)
            _doors.SetNextStateChange(uid, TimeSpan.FromSeconds(3));
    }

    private bool GrowNest(EntityUid uid)
    {
        var built = Build(uid, Growth);
        foreach (var offset in Neighbours)
            built |= Build(uid, Floor, offset);
        return built;
    }

    protected virtual bool BlocksGrowth(EntityUid item)
    {
        return HasComp<DoorComponent>(item) ||
               TryComp<PhysicsComponent>(item, out var body) && body.CanCollide &&
               (body.CollisionLayer & (int)CollisionGroup.Impassable) != 0;
    }

    protected bool Build(EntityUid uid, EntProtoId prototype, Vector2i offset = default, EntityUid? seed = null)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return false;

        var tile = MapSystem.TileIndicesFor(grid, map, xform.Coordinates) + offset;
        if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty || _turf.IsSpace(floor))
            return false;

        if (prototype == Spores && TooManySporeTraps(grid, map, tile))
            return false;

        var covered = false;
        foreach (var item in MapSystem.GetAnchoredEntities(grid, map, tile))
        {
            if (BlocksGrowth(item))
                return false;

            if (!TryComp<KsBiomassComponent>(item, out var biomass))
                continue;

            if (!biomass.Floor || prototype == Floor)
                return false;

            covered = true;
        }

        // Like mime walls, these anchored entities must be recreated on
        // re-prediction. Robust removes the local copies on reconciliation.
        var center = MapSystem.GridTileToLocal(grid, map, tile);
        if (!covered && prototype != Floor)
            PredictedSpawnAtPosition(Floor, center);

        var tissue = PredictedSpawnAtPosition(prototype, center);
        if (seed != null)
            Comp<KsBiomassComponent>(tissue).Seed = seed;
        return true;
    }

    // Match the original three-tile neighbourhood limit. Use grid anchors
    // instead of a physics query, so predicted and authoritative traps count
    // alike even when they have non-hard fixtures.
    private bool TooManySporeTraps(EntityUid grid, MapGridComponent map, Vector2i center)
    {
        var count = 0;
        for (var x = -3; x <= 3; x++)
        for (var y = -3; y <= 3; y++)
        {
            foreach (var item in MapSystem.GetAnchoredEntities(grid, map, center + new Vector2i(x, y)))
            {
                if (!EntityManager.IsQueuedForDeletion(item) &&
                    TryComp<KsBiomassComponent>(item, out var mass) && mass.Spores && ++count >= 2)
                    return true;
            }
        }

        return false;
    }
}
