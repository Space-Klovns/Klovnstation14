using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     How a gun's shots scatter: each one lands anywhere in a cone that starts at <see cref="Min"/>, widens by
///         <see cref="Increase"/> a shot up to <see cref="Max"/>, and narrows by <see cref="Decay"/> every second.
/// </summary>
public readonly record struct KsGunSpread(Angle Min, Angle Max, Angle Increase, Angle Decay)
{
    /// <summary>
    ///     The gun's own numbers, before anything modifies them.
    /// </summary>
    public static KsGunSpread FromGun(GunComponent gunComponent)
        => new(gunComponent.MinAngle, gunComponent.MaxAngle, gunComponent.AngleIncrease, gunComponent.AngleDecay);

    /// <summary>
    ///     With the gun held in both hands.
    /// </summary>
    public KsGunSpread Wielded(GunWieldBonusComponent bonusComponent)
        => new(Min + bonusComponent.MinAngle,
            Max + bonusComponent.MaxAngle,
            Increase + bonusComponent.AngleIncrease,
            Decay + bonusComponent.AngleDecay);

    /// <summary>
    ///     Made into a cone that can exist. Bonuses are flat, so one meant for a wilder gun takes a steadier one below
    ///         zero, and a cone of -145 degrees is as wide as one of 145.
    /// </summary>
    public KsGunSpread Clamped()
    {
        var min = AtLeast(Min, Angle.Zero);
        return new KsGunSpread(min, AtLeast(Max, min), AtLeast(Increase, Angle.Zero), AtLeast(Decay, Angle.Zero));
    }

    private static Angle AtLeast(Angle angle, Angle floor)
        => angle.Theta < floor.Theta ? floor : angle;
}
