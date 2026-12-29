using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Player;

namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     Applies <see cref="KsUnsteadyAimComponent"/>. A gun keeps its spread until it is refreshed, so the held ones are
///         whenever they change hands or the body changes who controls it.
/// </summary>
public sealed partial class KsUnsteadyAimSystem : EntitySystem
{
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<GunComponent> _gunQuery = default!;

    [SubscribeLocalEvent]
    private void OnRefreshGun(Entity<KsUnsteadyAimComponent> entity, ref GunRefreshModifiersEvent args)
    {
        // Still found, though shutting down, by the refresh that undoes it.
        if (entity.Comp.LifeStage > ComponentLifeStage.Running || !_actorQuery.HasComp(entity))
            return;

        args.MinAngle += entity.Comp.ExtraMinAngle;
        args.MaxAngle += entity.Comp.ExtraMaxAngle;
        args.AngleIncrease *= entity.Comp.IncreaseMultiplier;
        args.AngleDecay *= entity.Comp.DecayMultiplier;
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsUnsteadyAimComponent> entity, ref ComponentStartup args)
        => RefreshHeldGuns(entity);

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsUnsteadyAimComponent> entity, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(entity))
            RefreshHeldGuns(entity);
    }

    // By-value events, so no Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnPlayerAttached(EntityUid uid, KsUnsteadyAimComponent component, PlayerAttachedEvent args)
        => RefreshHeldGuns(uid);

    [SubscribeLocalEvent]
    private void OnPlayerDetached(EntityUid uid, KsUnsteadyAimComponent component, PlayerDetachedEvent args)
    {
        if (!TerminatingOrDeleted(uid))
            RefreshHeldGuns(uid);
    }

    [SubscribeLocalEvent]
    private void OnEquipHand(EntityUid uid, KsUnsteadyAimComponent component, DidEquipHandEvent args)
        => RefreshGun(args.Equipped);

    [SubscribeLocalEvent]
    private void OnUnequipHand(EntityUid uid, KsUnsteadyAimComponent component, DidUnequipHandEvent args)
        => RefreshGun(args.Unequipped);

    private void RefreshHeldGuns(EntityUid uid)
    {
        foreach (var heldUid in _handsSystem.EnumerateHeld(uid))
        {
            RefreshGun(heldUid);
        }
    }

    private void RefreshGun(EntityUid uid)
    {
        if (_gunQuery.HasComp(uid) && !TerminatingOrDeleted(uid))
            _gunSystem.RefreshModifiers(uid);
    }
}
