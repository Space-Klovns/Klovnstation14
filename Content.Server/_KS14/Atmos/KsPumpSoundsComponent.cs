using Content.Shared._KS14.Audio.ContinuousSound;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Atmos;

/// <summary>
///     Plays <see cref="IdleSound"/> while this pump is running and moving no gas, and <see cref="ActiveSound"/> while
///         it moves gas, at most one at a time and neither while it is off or unpowered.
/// </summary>
[RegisterComponent]
[Access(typeof(KsPumpSoundsSystem))]
public sealed partial class KsPumpSoundsComponent : Component
{
    [DataField]
    public ProtoId<KsContinuousSoundPrototype> IdleSound = "KsPumpIdle";

    [DataField]
    public ProtoId<KsContinuousSoundPrototype> ActiveSound = "KsPumpActive";

    /// <summary>
    ///     What the sounds were last set to. Null until the first update, which then states the truth once.
    /// </summary>
    [ViewVariables]
    public KsPumpSoundState? State;
}

public enum KsPumpSoundState : byte
{
    Off,
    Idle,
    Active,
}
