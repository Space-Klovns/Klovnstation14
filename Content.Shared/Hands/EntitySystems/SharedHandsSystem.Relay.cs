using Content.Shared._KS14.ComplexShove; // KS14
using Content.Shared._KS14.Language; // KS14
using Content.Shared.Atmos;
using Content.Shared.Camera;
using Content.Shared.Cuffs;
using Content.Shared.Hands.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable;

namespace Content.Shared.Hands.EntitySystems;

public abstract partial class SharedHandsSystem
{
    private void InitializeRelay()
    {
        SubscribeLocalEvent<HandsComponent, GetEyeOffsetRelayedEvent>(RelayEvent);
        SubscribeLocalEvent<HandsComponent, GetEyePvsScaleRelayedEvent>(RelayEvent);
        SubscribeLocalEvent<HandsComponent, RefreshMovementSpeedModifiersEvent>(RelayEvent);

        // By-ref events.
        SubscribeLocalEvent<HandsComponent, ExtinguishEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, ProjectileReflectAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, HitScanReflectAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, WieldAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, KsRefreshLanguagesEvent>(RefRelayEvent); // KS14
        SubscribeLocalEvent<HandsComponent, UnwieldAttemptEvent>(RefRelayEvent);
        SubscribeLocalEvent<HandsComponent, KsGetShoveImmunityEvent>(RefRelayEvent); // KS14
        SubscribeLocalEvent<HandsComponent, TargetHandcuffedEvent>(RefRelayEvent);
    }

    private void RelayEvent<T>(Entity<HandsComponent> entity, ref T args) where T : EntityEventArgs
    {
        CoreRelayEvent(entity, ref args);
    }

    private void RefRelayEvent<T>(Entity<HandsComponent> entity, ref T args)
    {
        // KS14 start: no wrapper is made when nothing is held
        if (CoreRelayEvent(entity, ref args) is { } ev)
            args = ev.Args;
        // KS14 end
    }

    // KS14 start: the hands are walked here, not through EnumerateHeld, and the wrapper made only for a held item, so
    //      that an empty-handed relay, raised for every eye every frame, allocates nothing
    private HeldRelayedEvent<T>? CoreRelayEvent<T>(Entity<HandsComponent> entity, ref T args)
    {
        HeldRelayedEvent<T>? ev = null;

        // The active hand's item first, as EnumerateHeld has it.
        if (TryGetActiveItem(entity.AsNullable(), out var activeHeld))
            KsRelayToHeld(activeHeld.Value, args, ref ev);

        foreach (var name in entity.Comp.SortedHands)
        {
            if (name != entity.Comp.ActiveHandId && TryGetHeldItem(entity.AsNullable(), name, out var held))
                KsRelayToHeld(held.Value, args, ref ev);
        }

        return ev;
    }

    private void KsRelayToHeld<T>(EntityUid held, T args, ref HeldRelayedEvent<T>? ev)
    {
        var relayed = ev ??= new HeldRelayedEvent<T>(args);
        RaiseLocalEvent(held, ref relayed);
    }
    // KS14 end
}
