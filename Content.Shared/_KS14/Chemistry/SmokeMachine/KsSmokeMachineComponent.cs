using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Chemistry.SmokeMachine;

/// <summary>
///     tgstation's smoke machine: while on, it puffs smoke carrying its tank's reagents every <see cref="PuffInterval"/>,
///         unless smoke still sits on its own tile, and drains its tank every second it runs, faster at higher settings.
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
    [DataField]
    public int RangePerSetting = 3;

    /// <summary>
    ///     Units of the tank used per second of running, per setting: setting 2 uses twice this.
    /// </summary>
    [DataField]
    public FixedPoint2 UsePerSecondPerSetting = 5;

    /// <summary>
    ///     The most reagent a puff carries; it copies the tank's mix, up to this much.
    /// </summary>
    [DataField]
    public FixedPoint2 CarryLimit = 20;

    [DataField]
    public TimeSpan PuffInterval = TimeSpan.FromSeconds(2);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPuff;

    /// <summary>
    ///     How often the running machine takes its use from the tank.
    /// </summary>
    [DataField]
    public TimeSpan DrainInterval = TimeSpan.FromSeconds(1);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextDrain;

    [DataField]
    public EntProtoId SmokePrototype = "KsSmokeMachineSmoke";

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
