using System.Runtime.CompilerServices;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;
using DependencyAttribute = Robust.Shared.IoC.DependencyAttribute;


namespace Content.Shared._KS14.TeslaGate;

public abstract partial class SharedTeslaGateSystem : EntitySystem
{
    [Dependency] protected SharedAudioSystem AudioSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLight = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;

    public bool IsFinishedShocking(TeslaGateComponent teslaGateComponent) => _gameTiming.CurTime > teslaGateComponent.LastShockTime + teslaGateComponent.ShockLength;

    /// <returns>The time to the next pulse, which the safety wire can change.</returns>
    protected static TimeSpan GetPulseInterval(TeslaGateComponent teslaGateComponent)
        => teslaGateComponent.IsIntervalHacked ? teslaGateComponent.HackedPulseInterval : teslaGateComponent.PulseInterval;

    protected void UpdateAppearance(Entity<TeslaGateComponent> teslaGate, bool active)
    {
        _appearanceSystem.SetData(teslaGate, TeslaGateVisuals.ShockingState, active ? TeslaGateVisualState.Active : TeslaGateVisualState.Inactive);
        _pointLight.SetEnabled(teslaGate.Owner, active);

        Dirty(teslaGate);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected bool CanStartWork(EntityUid uid)
    {
        if (!_powerReceiverSystem.IsPowered(uid))
            return false;

        return true;
    }

    public void Enable(Entity<TeslaGateComponent> teslaGate)
    {
        var (uid, teslaGateComponent) = teslaGate;

        if (CanStartWork(uid))
            AudioSystem.PlayPvs(teslaGateComponent.StartingSound, uid);

        ResetAccumulator(teslaGateComponent);
        teslaGateComponent.Enabled = true;

        Dirty(teslaGate);
    }

    /// <summary>
    ///     Switches the gate off for good: without power too, it won't come back on with it.
    /// </summary>
    public void Disable(Entity<TeslaGateComponent> teslaGate)
    {
        teslaGate.Comp.Enabled = false;
        teslaGate.Comp.WasDisabledByPower = false;
        ResetAccumulator(teslaGate);

        Dirty(teslaGate);
    }

    [SubscribeLocalEvent]
    private void OnPowerChange(Entity<TeslaGateComponent> teslaGate, ref PowerChangedEvent args)
    {
        if (args.Powered)
        {
            if (teslaGate.Comp.WasDisabledByPower)
            {
                Enable(teslaGate);
                teslaGate.Comp.WasDisabledByPower = false;
            }
        }
        else
        {
            var resume = teslaGate.Comp.WasDisabledByPower || teslaGate.Comp.Enabled;
            Disable(teslaGate);
            teslaGate.Comp.WasDisabledByPower = resume;
        }
    }

    protected void ResetAccumulator(TeslaGateComponent teslaGateComponent)
    {
        teslaGateComponent.NextPulse = _gameTiming.CurTime + GetPulseInterval(teslaGateComponent);
        teslaGateComponent.LastShockTime = TimeSpan.Zero; // Not MinValue, which can't be saved relative to the current time.
    }
}
