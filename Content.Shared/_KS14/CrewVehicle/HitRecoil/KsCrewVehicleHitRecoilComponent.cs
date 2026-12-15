namespace Content.Shared._KS14.CrewVehicle.HitRecoil;

/// <summary>
///     On a crew vehicle's hull: when the hull takes damage, the camera of everyone inside it (in the interior, or looking
///         out from a view seat) is kicked away from the damage's source. The kick grows with the damage dealt, up to
///         <see cref="MaxKick"/>.
/// </summary>
/// <remarks>
///     The kick is <c>Scale * MaxKick * min(damage / SaturationDamage, 1)</c> tiles of camera offset, nothing below
///         <see cref="MinDamage"/>. Damage is what the hull finally took, after its modifier set.
/// </remarks>
[RegisterComponent]
public sealed partial class KsCrewVehicleHitRecoilComponent : Component
{
    /// <summary>
    ///     A multiplier on every kick, for turning the whole effect up or down.
    /// </summary>
    [DataField]
    public float Scale = 1f;

    /// <summary>
    ///     The damage, in one hit, that gives the full <see cref="MaxKick"/>. More does not kick harder.
    /// </summary>
    [DataField]
    public float SaturationDamage = 100f;

    /// <summary>
    ///     The kick, in tiles of camera offset, at <see cref="SaturationDamage"/> and above, before <see cref="Scale"/>.
    /// </summary>
    [DataField]
    public float MaxKick = 0.5f;

    /// <summary>
    ///     A hit that deals less than this does nothing.
    /// </summary>
    [DataField]
    public float MinDamage = 1f;

    /// <summary>
    ///     When the damage has no usable source (an explosion, which names none, or a source that is gone), the kick is this
    ///         much of what it would be, along the hull's own axis, back toward its rear.
    /// </summary>
    [DataField]
    public float UnlocatedFactor = 0.5f;
}
