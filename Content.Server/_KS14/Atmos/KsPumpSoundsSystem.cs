using Content.Server.Atmos.Piping.Binary.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Audio;

namespace Content.Server._KS14.Atmos;

/// <summary>
///     Which loop a pump plays. The pump systems switch the pump's <see cref="AmbientSoundComponent"/> on while they move
///         gas and off otherwise, and nothing else writes it, so after they run its flag says whether gas moved: that
///         is the signal, and the pump's ambient sound itself is kept inaudible (range 0) so it doesn't double the
///         active loop. The continuous sounds are set only when the resulting state differs from the last.
/// </summary>
public sealed partial class KsPumpSoundsSystem : EntitySystem
{
    [Dependency] private KsSharedContinuousSoundSystem _continuousSoundSystem = default!;
    [Dependency] private PowerReceiverSystem _powerReceiverSystem = default!;

    [SubscribeLocalEvent(after: [typeof(GasPressurePumpSystem), typeof(GasVolumePumpSystem)])]
    private void OnPumpUpdate(Entity<KsPumpSoundsComponent> entity, ref AtmosDeviceUpdateEvent args)
    {
        UpdateState(entity);
    }

    [SubscribeLocalEvent]
    private void OnPumpLeaveAtmosphere(Entity<KsPumpSoundsComponent> entity, ref AtmosDeviceDisabledEvent args)
    {
        SetState(entity, KsPumpSoundState.Off);
    }

    /// <summary>
    ///     Works out the pump's state and changes the sounds only if it differs from the last.
    /// </summary>
    public void UpdateState(Entity<KsPumpSoundsComponent> entity)
    {
        var state = TryComp<AmbientSoundComponent>(entity, out var ambientSoundComponent) && ambientSoundComponent.Enabled
            ? KsPumpSoundState.Active
            : IsRunning(entity.Owner) ? KsPumpSoundState.Idle : KsPumpSoundState.Off;

        SetState(entity, state);
    }

    private void SetState(Entity<KsPumpSoundsComponent> entity, KsPumpSoundState state)
    {
        if (state == entity.Comp.State)
            return;

        entity.Comp.State = state;
        _continuousSoundSystem.SetActive(entity, entity.Comp.IdleSound, state == KsPumpSoundState.Idle);
        _continuousSoundSystem.SetActive(entity, entity.Comp.ActiveSound, state == KsPumpSoundState.Active);
    }

    private bool IsRunning(EntityUid pumpUid)
    {
        var enabled = TryComp<GasPressurePumpComponent>(pumpUid, out var pressurePump) && pressurePump.Enabled
            || TryComp<GasVolumePumpComponent>(pumpUid, out var volumePump) && volumePump.Enabled;

        return enabled && _powerReceiverSystem.IsPowered(pumpUid);
    }
}
