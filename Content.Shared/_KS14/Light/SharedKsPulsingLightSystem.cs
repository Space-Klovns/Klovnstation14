namespace Content.Shared._KS14.Light;

/// <summary>
///     Starts and stops a light's pulse (<see cref="KsPulsingLightComponent"/>); the client animates it.
/// </summary>
public abstract partial class SharedKsPulsingLightSystem : EntitySystem
{
    /// <summary>
    ///     Pulses the light as <paramref name="pulse"/> says, or stops it pulsing if null.
    /// </summary>
    public void SetPulse(EntityUid uid, KsLightPulse? pulse)
    {
        if (pulse == null)
        {
            RemComp<KsPulsingLightComponent>(uid);
            return;
        }

        var pulsingComponent = EnsureComp<KsPulsingLightComponent>(uid);
        if (pulse.Equals(pulsingComponent.Pulse))
            return;

        pulsingComponent.Pulse = pulse;
        Dirty(uid, pulsingComponent);
    }
}
