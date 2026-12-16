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
    ///     The container in the car's <c>ContainerContainer</c> that stored slippery items (peels) are held in.
    /// </summary>
    [DataField]
    public string PeelContainerId = "peels";

    /// <summary>
    ///     Most occupants it can hold, the driver included.
    /// </summary>
    [DataField]
    public int Capacity = 256;

    [DataField]
    public TimeSpan EntryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How long a crash or a successful resist stuns everyone ejected (cannot act).
    /// </summary>
    [DataField]
    public TimeSpan CrashStun = TimeSpan.FromSeconds(8);

    /// <summary>
    ///     How long a crash or a successful resist knocks everyone ejected down (lying).
    /// </summary>
    [DataField]
    public TimeSpan CrashKnockdown = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How many pieces of clown attire a self-entrant must wear to become the driver of a driverless car.
    /// </summary>
    [DataField]
    public int RequiredClownAttire = 2;

    /// <summary>
    ///     Radius of the ring ejected occupants are placed on around the car.
    /// </summary>
    [DataField]
    public float EjectRadius = 1f;

    /// <summary>
    ///     Chance that an outsider clicking the car pulls the driver out instead of ejecting everyone.
    /// </summary>
    [DataField]
    public float EjectDriverChance = 0.4f;

    /// <summary>
    ///     How long the driver is knocked down when an outsider pulls them out or ejects everyone.
    /// </summary>
    [DataField]
    public TimeSpan EjectKnockdown = TimeSpan.FromSeconds(2);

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
    ///     The action the driver drops a banana peel with.
    /// </summary>
    [DataField]
    public EntProtoId<InstantActionComponent> DropPeelAction = "KsClownCarActionDropPeel";

    /// <summary>
    ///     The drop-peel action, in the car's own action container, networked like <see cref="ExitActionEntity"/>.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public EntityUid? DropPeelActionEntity;

    /// <summary>
    ///     The engine idle loop, on while there is a driver.
    /// </summary>
    [DataField]
    public ProtoId<KsContinuousSoundPrototype> EngineSound = "KsClownCarEngine";

    /// <summary>
    ///     Played while a driver is moving the car, throttled by <see cref="RevEngineCooldown"/>.
    /// </summary>
    [DataField]
    public SoundSpecifier? RevEngineSound;

    [DataField]
    public TimeSpan RevEngineCooldown = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     When the engine rev sound may next play. A cosmetic cache, kept separately on each side.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan RevEngineNext;

    [DataField]
    public SoundSpecifier? ClickSound;

    [DataField]
    public SoundSpecifier? ShoveSound;

    [DataField]
    public SoundSpecifier? CrashSound;

    [DataField]
    public SoundSpecifier? CrashPinsSound;

    [DataField]
    public SoundSpecifier? RamSound;

    [DataField]
    public SoundSpecifier? HitHeavySound;

    [DataField]
    public SoundSpecifier? ShatterSound;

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
    ///     How long the little wobble while driving lasts.
    /// </summary>
    [DataField]
    public TimeSpan MoveWobbleTime = TimeSpan.FromSeconds(0.25);

    [DataField]
    public float MoveWobbleAmplitude = 1.5f;

    [DataField]
    public float MoveWobbleFrequency = 4f;

    /// <summary>
    ///     Amplitude of the client-side squash/stretch scale bounce while driving.
    /// </summary>
    [DataField]
    public float MoveBounceAmplitude = 0.08f;

    [DataField]
    public float MoveBounceFrequency = 6f;

    /// <summary>
    ///     Whether only standing mobs are kidnapped when hit; downed mobs are stunned and squished instead.
    /// </summary>
    [DataField]
    public bool KidnapOnlyStanding = true;

    /// <summary>
    ///     How long a standing mob hit by the car is paralyzed before being pulled in.
    /// </summary>
    [DataField]
    public TimeSpan KidnapStun = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     How long a downed mob run over by the car is paralyzed while squished.
    /// </summary>
    [DataField]
    public TimeSpan SmushStun = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How long a downed mob stays squished after being run over.
    /// </summary>
    [DataField]
    public TimeSpan SmushDuration = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How many times run-over squishes can stack before a mob is as squished as the car can make it.
    /// </summary>
    [DataField]
    public int SmushMaxLevel = 3;

    [DataField]
    public SoundSpecifier? SquishSound;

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
