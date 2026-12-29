namespace Content.Shared._KS14.Klovnmed.DismembermentByDamage;

/// <summary>
///     How a dismemberment threshold falls as its body takes damage: unchanged up to <see cref="Start"/>, then along a
///         curve, fastest at first, to <see cref="MinimumMultiplier"/> of itself at <see cref="End"/>.
/// </summary>
[DataDefinition]
public sealed partial class KsDismembermentWeakening
{
    /// <summary>
    ///     How much damage the body takes before the threshold starts to fall.
    /// </summary>
    [DataField]
    public float Start = 200f;

    /// <summary>
    ///     The damage at which the threshold falls no further.
    /// </summary>
    [DataField]
    public float End = 400f;

    /// <summary>
    ///     What the threshold is multiplied by in the end.
    /// </summary>
    [DataField]
    public float MinimumMultiplier = 0.25f;

    /// <returns>What to multiply the threshold by on a body with this much damage.</returns>
    public float Evaluate(float damage)
    {
        if (damage <= Start)
            return 1f;

        if (damage >= End)
            return MinimumMultiplier;

        var remaining = (End - damage) / (End - Start);
        return MathHelper.Lerp(MinimumMultiplier, 1f, remaining * remaining);
    }
}
