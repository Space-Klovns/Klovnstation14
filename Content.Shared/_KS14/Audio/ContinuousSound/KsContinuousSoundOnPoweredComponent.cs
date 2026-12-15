using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Plays a continuous sound while this machine is powered
///         (<see cref="Content.Shared.Power.Components.SharedApcPowerReceiverComponent"/>).
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsContinuousSoundTriggerSystem))]
public sealed partial class KsContinuousSoundOnPoweredComponent : Component
{
    [DataField(required: true)]
    public ProtoId<KsContinuousSoundPrototype> Sound;
}
