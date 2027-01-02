using Content.Client.Weapons.Ranged.Components;
using Content.Shared._KS14.Weapons.Ranged.GunSwitching;
using Robust.Client.UserInterface;

namespace Content.Client.Weapons.Ranged.Systems;

// Partial: the ammo counter of a gun that switches guns shows the selected one's.
public sealed partial class GunSystem
{
    // Both only queue. The counter follows whatever is selected once the frame's ticks, and any prediction played over a
    //      state, are done.
    [SubscribeLocalEvent]
    private void OnGunSwitched(Entity<GunSwitchingComponent> entity, ref GunSwitchedEvent args)
    {
        _ammoCountersToRefresh.Add(entity);
    }

    [SubscribeLocalEvent]
    private void OnGunSwitchingAfterAutoHandleState(Entity<GunSwitchingComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        _ammoCountersToRefresh.Add(entity);
    }

    private void KsMakeCounterHolder(Entity<AmmoCounterComponent> entity)
    {
        entity.Comp.KsHolder = _ksGunSwitchingQuery.HasComp(entity) ? new Control { HorizontalExpand = true } : null;
    }

    private void KsFillCounterHolder(Entity<AmmoCounterComponent> entity)
    {
        entity.Comp.KsCounterGunUid = KsGetSwitchedGunUid(entity);
        if (entity.Comp.Control != null)
            entity.Comp.KsHolder?.AddChild(entity.Comp.Control);
    }

    /// <summary>
    ///     Replaces the counter if it was made for another gun than the one selected now.
    /// </summary>
    private void KsFollowSwitchedGun(Entity<AmmoCounterComponent> entity)
    {
        if (entity.Comp.KsHolder != null && entity.Comp.KsCounterGunUid != KsGetSwitchedGunUid(entity))
            RefreshControl(entity);
    }
}
