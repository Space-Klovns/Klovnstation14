namespace Content.Shared._KS14.Light;

/// <summary>
///     A light's brightness rising and falling: from its own energy down to <see cref="Minimum"/> of it and back, once
///         each <see cref="Period"/>. Every light with the same pulse is in step, as it follows the game clock.
/// </summary>
[DataDefinition, Serializable, Robust.Shared.Serialization.NetSerializable]
public sealed partial class KsLightPulse : IEquatable<KsLightPulse>
{
    [DataField(required: true)]
    public TimeSpan Period;

    /// <summary>
    ///     The share of the light's own energy at the bottom of the pulse.
    /// </summary>
    [DataField(required: true)]
    public float Minimum;

    /// <summary>
    ///     What the light's energy is multiplied by at <paramref name="time"/>: 1 at the top, <see cref="Minimum"/> at
    ///         the bottom.
    /// </summary>
    public float GetFactor(TimeSpan time)
    {
        if (Period <= TimeSpan.Zero)
            return 1f;

        var phase = (float) (time.TotalSeconds % Period.TotalSeconds / Period.TotalSeconds);
        var height = 0.5f + 0.5f * MathF.Cos(phase * MathF.Tau);
        return Minimum + (1f - Minimum) * height;
    }

    public bool Equals(KsLightPulse? other)
    {
        return other is not null && Period == other.Period && Minimum.Equals(other.Minimum);
    }

    public override bool Equals(object? obj)
    {
        return obj is KsLightPulse other && Equals(other);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Period, Minimum);
    }
}
