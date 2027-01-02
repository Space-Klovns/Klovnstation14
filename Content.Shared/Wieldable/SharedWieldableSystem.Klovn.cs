using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Hands.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable.Components;

namespace Content.Shared.Wieldable;

public abstract partial class SharedWieldableSystem
{
    /// <summary>
    ///     KS14 - unwieldall but it returns a boolean if someone has been unwielded - required for a specific bit of demoncode
    /// </summary>
    /// <param name="force">If this is true we will bypass UnwieldAttemptEvent.</param>
    public bool TryUnwieldAll(Entity<HandsComponent?> wielderEntity, bool force = false)
    {
        var result = false;
        foreach (var heldUid in _hands.EnumerateHeld(wielderEntity))
        {
            if (TryComp<WieldableComponent>(heldUid, out var wieldableComponent))
                result |= TryUnwield((heldUid, wieldableComponent), wielderEntity, force);
        }

        return result;
    }

    /// <summary>
    ///     Sets whether the item counts as wielded, whoever holds it if anyone, and without the wield events. A gun takes
    ///         its wield bonus along.
    /// </summary>
    public void KsSetWieldedUnsafe(Entity<WieldableComponent> entity, bool wielded)
    {
        SetWielded(entity, wielded);

        if (HasComp<GunWieldBonusComponent>(entity))
            _gun.RefreshModifiers(entity.Owner);
    }

    /// <summary>
    ///     Adds the difference between the gun's own spread and its one-handed one, so that it adds up with whatever else
    ///         modifies the gun in any order.
    /// </summary>
    private static void KsAddOneHandedSpread(GunWieldBonusComponent bonusComponent, ref GunRefreshModifiersEvent args)
    {
        var gunSpread = KsGunSpread.FromGun(args.Gun.Comp);
        var oneHandedSpread = gunSpread.OneHanded(bonusComponent, args.Gun.Comp.FireRate);
        args.MinAngle += oneHandedSpread.Min - gunSpread.Min;
        args.MaxAngle += oneHandedSpread.Max - gunSpread.Max;
        args.AngleIncrease += oneHandedSpread.Increase - gunSpread.Increase;
        args.AngleDecay += oneHandedSpread.Decay - gunSpread.Decay;
    }
}
