using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared.Actions.Components;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.ViewVariables;

namespace Content.Shared._KS14.ClownCar;

/// <summary>
///     A single-entity vehicle that holds its occupants hidden inside a container: entry, exit, ejection and resisting
///         are all predicted, with occupancy also kept as networked data in entry order.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true), AutoGenerateComponentPause]
[Access(typeof(KsClownCarSystem))]
public sealed partial class KsClownCarComponent : Component
{
    /// <summary>
    ///     The container in the car's <c>ContainerContainer</c> that occupants are held in.
    /// </summary>
    [DataField]
    public string ContainerId = "clown_car";

    /// <summary>
    ///     Most occupants it can hold, the driver included.
    /// </summary>
    [DataField]
    public int Capacity = 256;

    [DataField]
    public TimeSpan EntryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How long a crash or a successful resist stuns and knocks down everyone ejected.
    /// </summary>
    [DataField]
    public TimeSpan CrashStun = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     Radius of the ring ejected occupants are placed on around the car.
    /// </summary>
    [DataField]
    public float EjectRadius = 1f;

    [DataField]
    public SoundSpecifier? EnterSound;

    [DataField]
    public SoundSpecifier? ExitSound;

    /// <summary>
    ///     Everyone inside, in entry order.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public List<EntityUid> Occupants = new();

    /// <summary>
    ///     Whoever operates the car, or null while it is driverless. Removing the driver never promotes a passenger.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? Driver;

    /// <summary>
    ///     The action the driver leaves with.
    /// </summary>
    [DataField]
    public EntProtoId<InstantActionComponent> ExitAction = "KsClownCarActionExit";

    /// <summary>
    ///     The exit action, in the car's own action container. Networked so a predicting client can hand it to a
    ///         driver it predicts, and saved with the map so a loaded car keeps it.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public EntityUid? ExitActionEntity;

    /// <summary>
    ///     The engine idle loop, on while there is a driver.
    /// </summary>
    [DataField]
    public ProtoId<KsContinuousSoundPrototype> EngineSound = "KsClownCarEngine";

    [DataField]
    public TimeSpan ResistCooldown = TimeSpan.FromSeconds(1);

    [DataField]
    public float ResistAmount = 2f;

    [DataField]
    public float ResistThreshold = 60f;

    [DataField]
    public float ResistDecayPerSecond = 1f;

    [DataField]
    public TimeSpan ResistTwitchTime = TimeSpan.FromSeconds(0.4);

    [DataField]
    public float ResistTwitchAmplitude = 8f;

    [DataField]
    public float ResistTwitchFrequency = 6f;

    [DataField]
    public SoundSpecifier? ResistSound;

    /// <summary>
    ///     Invisible resist progress shared by all passengers, predicted on both sides. Decays lazily from
    ///         <see cref="ResistLastUpdated"/> only when someone resists.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public float ResistProgress;

    /// <summary>
    ///     When <see cref="ResistProgress"/> was last read or added to, for its lazy decay.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan ResistLastUpdated;
}
