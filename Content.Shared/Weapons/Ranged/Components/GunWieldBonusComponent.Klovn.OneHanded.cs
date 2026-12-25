namespace Content.Shared.Weapons.Ranged.Components;

// Partial: how the gun behaves held in one hand, worked out from how it behaves in two. The gun's own angles are the
//      widest it may get. See KsGunSpread.OneHanded for how these are used.
public sealed partial class GunWieldBonusComponent
{
    /// <summary>
    ///     How much wider than wielded the first one-handed shot is.
    /// </summary>
    [DataField]
    public Angle OneHandedExtraMin = Angle.FromDegrees(6);

    /// <summary>
    ///     The time between shots from which a gun counts as slow. It settles between shots, so the build-up never
    ///         reaches it, and it gets <see cref="OneHandedSlowExtraMin"/> instead of <see cref="OneHandedExtraMin"/>.
    /// </summary>
    [DataField]
    public TimeSpan OneHandedSlowInterval = TimeSpan.FromSeconds(0.8);

    /// <inheritdoc cref="OneHandedExtraMin"/>
    /// <seealso cref="OneHandedSlowInterval"/>
    [DataField]
    public Angle OneHandedSlowExtraMin = Angle.FromDegrees(12);

    /// <summary>
    ///     Held one-handed fire widens to the wielded maximum times this, plus <see cref="OneHandedExtraMax"/>.
    /// </summary>
    [DataField]
    public float OneHandedMaxScale = 3f;

    /// <inheritdoc cref="OneHandedMaxScale"/>
    [DataField]
    public Angle OneHandedExtraMax = Angle.FromDegrees(30);

    /// <summary>
    ///     How many more held shots after the first take one-handed fire to its widest.
    /// </summary>
    [DataField]
    public int OneHandedShotsToMax = 3;

    /// <summary>
    ///     How long one-handed fire takes to settle from its widest to its narrowest.
    /// </summary>
    [DataField]
    public TimeSpan OneHandedRecovery = TimeSpan.FromSeconds(3.5);

    /// <summary>
    ///     The build-up makes up for what the gun settles between two shots, up to this long: past it, taking your time
    ///         pays off.
    /// </summary>
    [DataField]
    public TimeSpan OneHandedHeldInterval = TimeSpan.FromSeconds(0.5);
}
