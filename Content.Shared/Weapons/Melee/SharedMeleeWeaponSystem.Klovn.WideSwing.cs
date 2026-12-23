using Content.Shared._KS14.Weapons.Melee;

namespace Content.Shared.Weapons.Melee;

public abstract partial class SharedMeleeWeaponSystem
{
    /// <summary>
    /// Whether a wide swing by the user can hit something in its arc, rather than pass over it.
    /// </summary>
    protected bool KsCanWideSwingHit(EntityUid userUid, EntityUid targetUid)
    {
        var ev = new KsCanWideSwingHitEvent(userUid);
        RaiseLocalEvent(targetUid, ref ev);
        return !ev.Cancelled;
    }
}
