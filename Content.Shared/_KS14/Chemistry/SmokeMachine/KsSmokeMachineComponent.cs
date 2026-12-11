using Content.Shared.Chemistry.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Chemistry.SmokeMachine;

/// <summary>
///     tgstation's smoke machine: while on, it puffs smoke every <see cref="PuffInterval"/>, unless smoke still sits on its
///         own tile. A puff moves up to <see cref="CarryLimit"/> of the tank's reagents into the smoke, so the tank is used
///         up by the puffs themselves and nothing is drained besides.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
[Access(typeof(KsSharedSmokeMachineSystem))]
public sealed partial class KsSmokeMachineComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool On;

    /// <summary>
    ///     The size setting, from 1 to <see cref="MaxSetting"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Setting = 1;

    [DataField, AutoNetworkedField]
    public int MaxSetting = 3;

    /// <summary>
    ///     The smoke's radius, in tiles, per setting. A puff fills the diamond of that radius.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int RangePerSetting = 3;

    /// <summary>
    ///     The most reagent a puff carries, taken out of the tank in the tank's mix.
    /// </summary>
    [DataField]
    public FixedPoint2 CarryLimit = 20;

    [DataField]
    public TimeSpan PuffInterval = TimeSpan.FromSeconds(2);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPuff;

    [DataField]
    public EntProtoId<SmokeComponent> SmokePrototype = "KsSmokeMachineSmoke";

    [DataField]
    public TimeSpan SmokeDuration = TimeSpan.FromSeconds(20);

    [DataField]
    public string Solution = "tank";

    /// <summary>
    ///     Played on every button the window sends, as the ChemMaster and dispenser do.
    /// </summary>
    [DataField]
    public SoundSpecifier ClickSound = new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg");
}
