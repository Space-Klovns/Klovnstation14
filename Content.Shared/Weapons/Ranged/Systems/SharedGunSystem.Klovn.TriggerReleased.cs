using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Player;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    ///     <see cref="StopShooting"/>, telling the gun if it had been firing.
    /// </summary>
    private void KsReleaseTrigger(Entity<GunComponent> gun, ICommonSession session)
    {
        var hadFired = gun.Comp.ShotCounter != 0;
        StopShooting(gun);

        if (!hadFired || session.AttachedEntity is not { } playerUid)
            return;

        var ev = new KsGunTriggerReleasedEvent(playerUid, session);
        RaiseLocalEvent(gun, ref ev);
    }
}
