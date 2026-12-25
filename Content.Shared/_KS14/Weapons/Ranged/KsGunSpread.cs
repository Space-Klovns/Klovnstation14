using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared._KS14.Weapons.Ranged;

/// <summary>
///     How a gun's shots scatter: each one lands anywhere in a cone that starts at <see cref="Min"/>, widens by
///         <see cref="Increase"/> a shot up to <see cref="Max"/>, and narrows by <see cref="Decay"/> every second.
/// </summary>
public readonly record struct KsGunSpread(Angle Min, Angle Max, Angle Increase, Angle Decay)
{
    /// <summary>
    ///     Stops a recovery time of zero from dividing by it.
    /// </summary>
    private const double MinRecoverySeconds = 0.01;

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
    ///     With the gun held in one hand: a first shot not much worse than <see cref="Wielded"/>, and a quick build-up
    ///         that is slow to settle. Worked out from the wielded spread, so it follows how good the gun is. The gun's own
    ///         numbers are the widest it gets.
    /// </summary>
    public KsGunSpread OneHanded(GunWieldBonusComponent bonusComponent, float fireRate)
    {
        // Two hands do nothing for this gun, so neither does the lack of one.
        var wielded = Wielded(bonusComponent);
        if (wielded == this || fireRate <= 0f)
            return this;

        wielded = wielded.Clamped();
        var interval = 1d / fireRate;
        var extraMin = interval >= bonusComponent.OneHandedSlowInterval.TotalSeconds
            ? bonusComponent.OneHandedSlowExtraMin
            : bonusComponent.OneHandedExtraMin;

        var min = Math.Min(Min.Theta, wielded.Min.Theta + extraMin.Theta);
        var max = Math.Min(Max.Theta, wielded.Max.Theta * bonusComponent.OneHandedMaxScale + bonusComponent.OneHandedExtraMax.Theta);
        max = Math.Max(min, max);

        var range = max - min;
        var decay = range / Math.Max(bonusComponent.OneHandedRecovery.TotalSeconds, MinRecoverySeconds);
        var settledBetweenShots = decay * Math.Min(interval, bonusComponent.OneHandedHeldInterval.TotalSeconds);
        var increase = settledBetweenShots + range / Math.Max(bonusComponent.OneHandedShotsToMax, 1);
        return new KsGunSpread(new Angle(min), new Angle(max), new Angle(increase), new Angle(decay));
    }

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
