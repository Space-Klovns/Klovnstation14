using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Network;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Minigames.Modifiers.Effects;

/// <summary>
///     Scales the spread of the guns a body holds. The body's <see cref="KsModifierAimComponent.Value"/> is copied onto
///     each held gun as a networked <see cref="KsModifierAimedGunComponent"/>, so the client's predicted spread matches.
/// </summary>
public sealed partial class KsModifierAimSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    // The loadout's gun is already in hand when modifiers are applied, so the body marks the guns it holds at startup.
    [SubscribeLocalEvent]
    private void OnBodyStartup(Entity<KsModifierAimComponent> ent, ref ComponentStartup args)
    {
        if (!_net.IsServer)
            return;

        foreach (var held in _hands.EnumerateHeld(ent.Owner))
            MarkGun(held, ent.Comp.Value);
    }

    // DidEquipHandEvent / DidUnequipHandEvent are by-value class events: Entity<T> handlers are not allowed (RA0054).
    [SubscribeLocalEvent]
    private void OnEquip(EntityUid uid, KsModifierAimComponent component, DidEquipHandEvent args)
    {
        if (_net.IsServer)
            MarkGun(args.Equipped, component.Value);
    }

    [SubscribeLocalEvent]
    private void OnUnequip(EntityUid uid, KsModifierAimComponent component, DidUnequipHandEvent args)
    {
        if (_net.IsServer)
            UnmarkGun(args.Unequipped);
    }

    [SubscribeLocalEvent]
    private void OnGunRefresh(Entity<KsModifierAimedGunComponent> gun, ref GunRefreshModifiersEvent args)
    {
        var value = gun.Comp.Value;
        args.MinAngle = Angle.FromDegrees(args.MinAngle.Degrees * value);
        args.MaxAngle = Angle.FromDegrees(args.MaxAngle.Degrees * value);
        args.AngleIncrease = Angle.FromDegrees(args.AngleIncrease.Degrees * value);
    }

    // A gun being deleted has nothing left to refresh.
    [SubscribeLocalEvent]
    private void OnGunShutdown(Entity<KsModifierAimedGunComponent> gun, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(gun.Owner))
            _gun.RefreshModifiers(gun.Owner);
    }

    private void MarkGun(EntityUid gun, float value)
    {
        if (!HasComp<GunComponent>(gun))
            return;

        EnsureComp<KsModifierAimedGunComponent>(gun).Value = value;
        _gun.RefreshModifiers(gun);
    }

    private void UnmarkGun(EntityUid gun)
    {
        if (!HasComp<KsModifierAimedGunComponent>(gun))
            return;

        RemComp<KsModifierAimedGunComponent>(gun);
        _gun.RefreshModifiers(gun);
    }
}
