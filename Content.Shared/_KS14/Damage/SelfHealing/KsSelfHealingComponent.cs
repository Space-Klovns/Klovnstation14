using Content.Shared.FixedPoint;

namespace Content.Shared._KS14.Damage.SelfHealing;

/// <summary>
///     Anything damageable with this heals by itself, at a steady rate, whatever the damage and whatever state it is in.
/// </summary>
[RegisterComponent]
public sealed partial class KsSelfHealingComponent : Component
{
    /// <summary>
    ///     Total damage healed every second, split evenly between the types there are.
    /// </summary>
    [DataField]
    public FixedPoint2 HealPerSecond = FixedPoint2.New(0.5f);
}
