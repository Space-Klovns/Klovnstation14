using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

// What is done to the main gun is done to the selected one first.
public sealed partial class GunSwitchingSystem
{
    public override void Initialize()
    {
        base.Initialize();

        // Relay common events
        SubscribeLocalEvent<GunSwitchingComponent, InteractUsingEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)]);
        SubscribeLocalEvent<GunSwitchingComponent, InteractHandEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)]);
        SubscribeLocalEvent<GunSwitchingComponent, UseInHandEvent>(RelayEventToSwitchedGunHandled, before: [typeof(SharedGunSystem)], after: [typeof(SharedWieldableSystem)]);
    }

    private void RelayGetVerbsEvent<TVerb>(EntityUid relayedUid, ref GetVerbsEvent<TVerb> args) where TVerb : Verb
    {
        var relayedArgs = new GetVerbsEvent<TVerb>(args.User, relayedUid, args.Using, args.Hands, args.CanInteract, args.CanComplexInteract, args.CanAccess, args.ExtraCategories, args.Verbs);
        RaiseLocalEvent(relayedUid, relayedArgs);

        // Shittiest replacement for a regression test there is
        DebugTools.Assert(ReferenceEquals(args.Verbs, relayedArgs.Verbs), "Passed set of Verbs is not the same object as the relayed set of Verbs; they are expected to be. FIX THIS");
    }

    [SubscribeLocalEvent(before: [typeof(SharedGunSystem)])]
    private void OnAfterInteract(Entity<GunSwitchingComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled ||
            entity.Comp.SelectedUid is not { } selectedUid)
            return;

        var relayedEv = new AfterInteractEvent(args.User, selectedUid, args.Target, args.ClickLocation, args.CanReach);
        RaiseLocalEvent(selectedUid, relayedEv);
        args.Handled = relayedEv.Handled;
    }

    private void RelayEventToSwitchedGunHandled<TEntityEventArgs>(Entity<GunSwitchingComponent> entity, ref TEntityEventArgs args) where TEntityEventArgs : HandledEntityEventArgs
    {
        if (args.Handled ||
            entity.Comp.SelectedUid is not { } selectedUid)
            return;

        RaiseLocalEvent(selectedUid, ref args);
    }
}
