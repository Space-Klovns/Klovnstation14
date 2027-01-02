using Content.Shared._KS14.Anomaly.Components;
using Content.Shared.Anomaly.Components;

namespace Content.Shared.Anomaly;

public abstract partial class SharedAnomalySystem
{
    /// <summary>
    ///     The least and the most often gases can make an anomaly pulse, as multiples of how often it would without them.
    /// </summary>
    private const float KsMinimumPulseFrequency = 0.05f;

    private const float KsMaximumPulseFrequency = 20f;

    [Dependency] private EntityQuery<AnomalyGasConsumerComponent> _ksGasConsumerQuery = default!;

    /// <summary>
    ///     How many times as often the gases around an anomaly make it pulse.
    /// </summary>
    private float KsGetPulseFrequency(EntityUid uid)
    {
        return _ksGasConsumerQuery.TryComp(uid, out var consumerComponent)
            ? Math.Clamp(consumerComponent.PulseFrequencyMultiplier, KsMinimumPulseFrequency, KsMaximumPulseFrequency)
            : 1f;
    }

    /// <summary>
    ///     How many times as strong the gases around an anomaly make its pulses.
    /// </summary>
    private float KsGetPulsePower(EntityUid uid)
    {
        return _ksGasConsumerQuery.TryComp(uid, out var consumerComponent)
            ? MathF.Max(0f, consumerComponent.PulsePowerMultiplier)
            : 1f;
    }

    /// <summary>
    ///     Sets how many times as often an anomaly pulses. The wait for the next pulse is shortened or lengthened to match, so
    ///         that gas counts for as long as it is there, and not only if it is there at the moment of a pulse.
    /// </summary>
    public void KsSetPulseFrequency(Entity<AnomalyGasConsumerComponent, AnomalyComponent> anomaly, float multiplier)
    {
        var oldFrequency = KsGetPulseFrequency(anomaly.Owner);
        anomaly.Comp1.PulseFrequencyMultiplier = multiplier;
        var frequency = KsGetPulseFrequency(anomaly.Owner);

        var remaining = anomaly.Comp2.NextPulseTime - Timing.CurTime;
        if (frequency == oldFrequency || remaining <= TimeSpan.Zero)
            return;

        anomaly.Comp2.NextPulseTime = Timing.CurTime + remaining * (oldFrequency / frequency);
        Dirty(anomaly.Owner, anomaly.Comp2);
    }
}
