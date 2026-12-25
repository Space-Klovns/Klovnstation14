using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.SupplyPod;

[Access(typeof(SharedSupplyPodSystem))]
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(true)]
public sealed partial class SupplyPodComponent : Component
{
    /// <summary>
    ///     Whether this pod has finished its descent. Unlike <see cref="ActiveSupplyPodComponent"/>,
    ///         which only announces its own addition and removal to clients that happen to be watching,
    ///         this survives the pod being out of PVS for the whole flight - so late viewers still see
    ///         the pod in the state it is actually in.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField]
    public bool Landed;

    /// <summary>
    ///     Height that this starts descent from/ascends to.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public float Height = 5f;

    /// <summary>
    ///     Maximum random angle to fall at.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public Angle AngularDeviation;

    #region Fall data
    /// <summary>
    ///     Amount of time taken to fall down to the ground.
    /// </summary>
    [DataField]
    public TimeSpan FallDuration = TimeSpan.Zero;

    /// <summary>
    ///     How much of the end of <see cref="FallDuration"/> the pod is seen falling, its sprite and trail hidden until
    ///         then; null for the whole of it. The fall is the same, played over this length. Lets something land long
    ///         after it was sent, its landing zone marked all the while, without hanging in the air the whole time. Set
    ///         through <see cref="SharedSupplyPodSystem.SetDescentDuration"/>.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan? DescentDuration;

    /// <summary>
    ///     Time from fall start that
    ///         the fall sound will be played.
    /// </summary>
    [DataField]
    public TimeSpan FallSoundDelay = TimeSpan.Zero;

    /// <summary>
    ///     Sound to be played at the LZ while the
    ///         pod is falling, if any.
    /// </summary>
    [DataField]
    public SoundSpecifier? FallSound = null;
    #endregion

    #region Impact data
    [DataField]
    public SoundSpecifier? ImpactSound = null;
    #endregion

    #region Launch data
    /// <summary>
    ///     Amount of time taken to rise back up to <see cref="Height"/> when launched
    ///         from the ground. tgstation's second half of a reverse pod's trip.
    /// </summary>
    [DataField]
    public TimeSpan LaunchDuration = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     Sound to be played where the pod stood when it is launched, if any.
    /// </summary>
    /// <remarks>
    ///     tgstation's <c>leavingSound</c>.
    /// </remarks>
    [DataField]
    public SoundSpecifier? LaunchSound = null;
    #endregion

    #region Trail
    /// <summary>
    ///     Trail entity spawned along the descent path, if any. Must carry a KsTrailComponent.
    /// </summary>
    [DataField]
    public EntProtoId? TrailProto = null;

    /// <summary>
    ///     How long the trail lingers after the pod lands. The pod itself is usually deleted
    ///         on impact, so the trail outlives it as its own entity.
    /// </summary>
    [DataField]
    public TimeSpan TrailLingerDuration = TimeSpan.FromSeconds(3.5);

    /// <summary>
    ///     The spawned trail. Server-side bookkeeping only - the client finds trails through
    ///         their own component.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? TrailEntity = null;
    #endregion
}

/// <summary>
///     Added to supply pods when they are in transit, removed afterwards.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(true), AutoGenerateComponentPause]
public sealed partial class ActiveSupplyPodComponent : Component
{
    /// <summary>
    ///     Where the pod is planning to impact.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField]
    public EntityCoordinates DestinationCoordinates;

    /// <summary>
    ///     Game-time of when the pod will finish descent/finish ascent.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField, AutoPausedField]
    public TimeSpan LaunchFinishTime;

    /// <summary>
    ///     Game-time of when the pod fall sound should be played.
    ///         Null while there is none to come: once it has played, and on the way up. Never a far-off time, which
    ///         overflows when the pod is unpaused.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField, AutoPausedField]
    public TimeSpan? FallSoundTime;

    /// <summary>
    ///     Angle that the pod comes in at. This is a counter-clockwise
    ///         offset from 'completely straight down' (0deg).
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField]
    public Angle Angle;

    /// <summary>
    ///     Whether the pod is rising away from the ground rather than falling towards it. The
    ///         client plays the descent animation backwards for these.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    [AutoNetworkedField]
    public bool Ascending;

    /// <summary>
    ///     Where an ascending pod comes back down. Server-side bookkeeping only - the descent leg
    ///         writes it into <see cref="DestinationCoordinates"/> when it starts.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityCoordinates? DropoffCoordinates;

    /// <summary>
    ///     Whether an ascending pod leaves for good: deleted at the top of its climb instead of
    ///         coming back down. Server-side bookkeeping only.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Departing;

    /// <summary>
    ///     <see cref="LaunchFinishTime"/> that the client is currently animating towards. Client-side
    ///         bookkeeping only; a pod flips from ascent to descent without the component ever being
    ///         removed, so this is what tells the client its animation is for the previous leg.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    [AutoPausedField]
    public TimeSpan? AnimatedFinishTime;

    /// <summary>
    ///     The sprite colour the pod had before any flight animation touched it. Client-side
    ///         bookkeeping only; the animation writes the sprite colour directly, so an ascent
    ///         leaves it fully transparent and the descent that follows cannot read the real colour
    ///         off the sprite any more.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Color? OriginalColor;
}

/// <summary>
///     Marks a supply pod that was spawned sitting on the ground, waiting to be launched, rather
///         than dropped in from orbit. tgstation's reversing pod between its two legs.
/// </summary>
[Access(typeof(SharedSupplyPodSystem))]
[RegisterComponent]
public sealed partial class UnlaunchedSupplyPodComponent : Component
{
}

[Access(typeof(SharedSupplyPodSystem))]
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState]
public sealed partial class SupplyPodDoorDrawerComponent : Component
{
    [DataField, AutoNetworkedField]
    public Angle Rotation = Angle.Zero;

    /// <summary>
    ///     Must point to an RSI, not raw texture.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public PrototypeLayerData DoorData;

    /// <summary>
    ///     Must point to an RSI, not raw texture.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public PrototypeLayerData DecalData;
}

[Serializable, NetSerializable]
public enum SupplyPodVisuals : byte
{
    /// <summary>
    ///     Boolean
    /// </summary>
    Landed,

    /// <summary>
    ///     Boolean
    /// </summary>
    Reversed
}
