using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared.Actions;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Maps;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Flood;

/// <summary>
/// SharedActionsSystem checks ownership, action blockers and cooldowns, then
/// replays the same event on prediction. Only accepted actions consume a delay.
/// </summary>
public abstract partial class SharedKsFloodSystem : EntitySystem
{
    [Dependency] protected SharedActionsSystem _actions = default!;
    [Dependency] protected SharedUserInterfaceSystem _hiveUi = default!;
    [Dependency] protected KsSharedFloodCarpetSystem CarpetSystem = default!;
    [Dependency] protected MobStateSystem State = default!;
    [Dependency] protected SharedBuckleSystem Buckle = default!;
    [Dependency] protected SharedContainerSystem Containers = default!;
    [Dependency] protected SharedMapSystem MapSystem = default!;
    [Dependency] protected TurfSystem _turf = default!;

    [SubscribeLocalEvent]
    private void OnAbility(EntityUid uid, KsFloodFormComponent form, KsFloodActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !CanUseAbilities(uid) ||
            args.Ability != FloodAbility.View && !TryGetAbilityOrigin((uid, form), out _))
            return;

        var builder = form.Form == FloodForm.Constructor;
        var leader = form.Form == FloodForm.Overseer;
        args.Handled = args.Ability switch
        {
            FloodAbility.Hive => _hiveUi.TryToggleUi(uid, KsFloodUiKey.Hive, uid),
            FloodAbility.View when leader && CanToggleView(uid, form) => TryChangeHive(uid, args.Ability),
            FloodAbility.Stalker or FloodAbility.Vanguard when form.Form == FloodForm.Combat && CarpetSystem.IsOnCarpet(uid) => TryChangeHive(uid, args.Ability),
            FloodAbility.Constructor when form.Form == FloodForm.Combat => TryChangeHive(uid, args.Ability),
            FloodAbility.Carrier when builder || form.Form == FloodForm.Combat => TryChangeHive(uid, args.Ability),
            FloodAbility.Overseer when builder && !form.Silenced => TryChangeHive(uid, args.Ability),
            FloodAbility.Reanimate when form.Form == FloodForm.Infector && !Buckle.IsBuckled(uid) => TryChangeHive(uid, args.Ability),
            FloodAbility.Infectors when builder || leader => TryChangeHive(uid, args.Ability),
            FloodAbility.Builders when leader => TryChangeHive(uid, args.Ability),
            _ => false,
        };
    }

    /// <summary>
    /// Whether a form is alive and free enough to use any ability.
    /// </summary>
    public bool CanUseAbilities(EntityUid uid)
        => State.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid) && !Containers.IsEntityOrParentInContainer(uid);

    /// <summary>
    /// Finds where a form's abilities take effect: at the body, or at the view of an overseer who is using one.
    /// </summary>
    /// <returns>False if the overseer or the view has lost its carpet, and the abilities with it.</returns>
    public bool TryGetAbilityOrigin(Entity<KsFloodFormComponent?> entity, out EntityUid originUid)
    {
        originUid = entity.Owner;
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        if (entity.Comp.View is not { } viewUid)
            return true;

        originUid = viewUid;
        return !TerminatingOrDeleted(viewUid) && CarpetSystem.IsOnCarpet(entity.Owner) &&
               CarpetSystem.IsOnCarpet(viewUid);
    }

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
}
