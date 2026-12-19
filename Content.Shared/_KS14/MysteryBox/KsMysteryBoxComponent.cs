using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.MysteryBox;

/// <summary>
///     A magical wooden crate that presents a random prize to whoever opens it. Ported from tgstation's
///         <c>/obj/structure/mystery_box</c>: clicking it with an empty hand while it is ready rolls through
///         a pool of prizes, and clicking it again while the chosen prize is presented puts that prize in
///         the opener's hands.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
[Access(typeof(KsSharedMysteryBoxSystem))]
public sealed partial class KsMysteryBoxComponent : Component
{
    /// <summary>
    ///     The explicit prize pool. Duplicates are allowed (they weight the pick). Ignored when
    ///     <see cref="PrizeComponents"/> is non-empty.
    /// </summary>
    [DataField]
    public List<EntProtoId> Prizes = new();

    /// <summary>
    ///     The query pool: if non-empty, the pool is every entity prototype that is not <c>Abstract</c>, not
    ///         hidden from the spawn menu, has no <c>DoNotMap</c> category, has a <c>Sprite</c>, and has every
    ///         component named here.
    /// </summary>
    [DataField]
    public ComponentRegistry PrizeComponents = new();

    /// <summary>
    ///     Prototype ids removed from a <see cref="PrizeComponents"/> query pool. Ignored for an explicit
    ///         <see cref="Prizes"/> pool.
    /// </summary>
    [DataField]
    public List<EntProtoId> ExcludedPrizes = new();

    /// <summary>
    ///     The icon shown before the first roll, while the prop is still rising.
    /// </summary>
    [DataField]
    public EntProtoId InitialDisplay = "WeaponRevolverPython";

    /// <summary>
    ///     How long the box rolls through the pool before settling on the prize.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ChooseDuration = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How long the prize sits claimable before it starts sinking back in.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan PresentDuration = TimeSpan.FromSeconds(3.5);

    /// <summary>
    ///     How long the prize takes to sink back into the box, still claimable throughout.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ExpireDuration = TimeSpan.FromSeconds(4.5);

    /// <summary>
    ///     How long the box stays closed after it closes, before it is ready again.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan CooldownDuration = TimeSpan.FromSeconds(2.7);

    /// <summary>
    ///     How long the box shakes for when it becomes ready again.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan ShakeDuration = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     Time between two shake steps.
    /// </summary>
    [DataField]
    public TimeSpan ShakeInterval = TimeSpan.FromSeconds(0.02);

    /// <summary>
    ///     How far, in pixels, the shake moves the box either way.
    /// </summary>
    [DataField]
    public int ShakePixels = 3;

    /// <summary>
    ///     Radius, in tiles, around the box that the present/take popups reach.
    /// </summary>
    [DataField]
    public float MessageRange = 3f;

    /// <summary>
    ///     Whether a claimed gun with a magazine slot also grants a spare of its starting magazine.
    /// </summary>
    [DataField]
    public bool GrantExtraMagazine = true;

    /// <summary>
    ///     The prop's vertical offset, in tiles, at the start of the rise (and at the end of the sink).
    /// </summary>
    [DataField]
    public float PrizeStartOffset = -0.25f;

    /// <summary>
    ///     The prop's vertical offset, in tiles, at the top of its rise.
    /// </summary>
    [DataField]
    public float PrizeEndOffset = 0.1875f;

    /// <summary>
    ///     The prop's scale at the start of the rise (and at the end of the sink).
    /// </summary>
    [DataField]
    public float PrizeStartScale = 0.5f;

    /// <summary>
    ///     The jingle played while the box rolls, cut off when the prize is claimed.
    /// </summary>
    [DataField]
    public SoundSpecifier JingleSound = new SoundPathSpecifier("/Audio/_KS14/MysteryBox/mbox_full.ogg");

    /// <summary>
    ///     Played as a prize is granted.
    /// </summary>
    [DataField]
    public SoundSpecifier GrantSound = new SoundPathSpecifier("/Audio/_KS14/MysteryBox/mbox_end.ogg");

    /// <summary>
    ///     Played as the box opens.
    /// </summary>
    [DataField]
    public SoundSpecifier OpenSound = new SoundPathSpecifier("/Audio/_KS14/MysteryBox/crate_open.ogg");

    /// <summary>
    ///     Played as the box closes.
    /// </summary>
    [DataField]
    public SoundSpecifier CloseSound = new SoundPathSpecifier("/Audio/_KS14/MysteryBox/crate_close.ogg");

    /// <summary>
    ///     The box's current phase.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsMysteryBoxState State = KsMysteryBoxState.Standby;

    /// <summary>
    ///     Game time at which the box was activated, the zero point of the whole timeline.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan ActivatedAt;

    /// <summary>
    ///     Game time at which the box becomes ready again after a close.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan ReadyAt;

    /// <summary>
    ///     The rolls chosen on activation, in order. The last is the prize. Rolled by the server only: a client that
    ///         predicts the activation empties it, and shows <see cref="InitialDisplay"/> until the server's arrive.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public List<EntProtoId> Rolls = new();

    /// <summary>
    ///     The audio entity of the playing jingle, so it can be cut on a claim. Not networked: the server's is the one
    ///         everyone else hears, the opener's client's is the copy it predicted.
    /// </summary>
    [ViewVariables]
    public EntityUid? JingleAudio;

    /// <summary>
    ///     The audio entity of the open sound, kept like <see cref="JingleAudio"/> so a client can cut a predicted copy
    ///         whose activation the server never confirmed.
    /// </summary>
    [ViewVariables]
    public EntityUid? OpenAudio;

    /// <summary>
    ///     The <see cref="ActivatedAt"/> of the activation <see cref="JingleAudio"/> and <see cref="OpenAudio"/> belong
    ///         to. Once the box shows another activation, or none, a client's predicted copies are stale.
    /// </summary>
    [ViewVariables]
    public TimeSpan OpenerSoundsActivatedAt;

    /// <summary>
    ///     The index into <see cref="Rolls"/> whose sprite the prize prop currently shows; −1 for
    ///         <see cref="InitialDisplay"/>. Client only.
    /// </summary>
    [ViewVariables, Access(Other = AccessPermissions.ReadWriteExecute)]
    public int ShownRoll = -2;

    /// <summary>
    ///     The roll change times for the current <see cref="ChooseDuration"/>, cached so the client's frame loop does
    ///         not allocate a list every frame. Client only.
    /// </summary>
    [ViewVariables, Access(Other = AccessPermissions.ReadWriteExecute)]
    public List<TimeSpan> RollTimes = new();

    /// <summary>
    ///     Whether the crate's sprite currently shows it open; null before the first frame. Client only.
    /// </summary>
    [ViewVariables, Access(Other = AccessPermissions.ReadWriteExecute)]
    public bool? ShownOpen;

    /// <summary>
    ///     Whether the prize prop currently carries the claimable outline. Client only.
    /// </summary>
    [ViewVariables, Access(Other = AccessPermissions.ReadWriteExecute)]
    public bool ShownClaimable;

    /// <summary>
    ///     The client-side entity that shows the rolling prize over the box while it is open: a copy of the rolled
    ///         prototype's whole sprite, drawn just above the box (so over its rays) and outlined while claimable.
    ///         Client only; null while the box is closed.
    /// </summary>
    [ViewVariables, Access(Other = AccessPermissions.ReadWriteExecute)]
    public EntityUid? PrizeProp;
}
