using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     A watch slaved to the raid's damping cycle: it buzzes whoever holds it at each warning the raid lists, and
///         tells the time left on examine. What the raid is doing, its warnings and when the routine buzz is due are
///         networked, so the holder's client buzzes on its own clock, at once and through lag, and the server's copy of
///         each popup is matched to it. What only the server learns (the purge, a response force, the power, the
///         holder's radiation) the server tells the holder.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedRaidWatchSystem))]
public sealed partial class KsRaidWatchComponent : Component
{
    /// <summary>
    ///     Played to the holder alone at a warning, and at <see cref="BuzzInterval"/> while they are on the raid map.
    /// </summary>
    [DataField]
    public SoundSpecifier? BuzzSound;

    /// <summary>
    ///     Played to the holder alone when the purge begins.
    /// </summary>
    [DataField]
    public SoundSpecifier? PurgeSound;

    /// <summary>
    ///     Played to the holder alone instead of the other sounds while the watch is garbled, and now and then
    ///         besides.
    /// </summary>
    [DataField]
    public SoundSpecifier? CrackleSound;

    /// <summary>
    ///     The stutter of a response force being set off.
    /// </summary>
    [DataField]
    public SoundSpecifier? ResponseSound;

    /// <summary>
    ///     The stutter of the raid facility's power coming up or going down.
    /// </summary>
    [DataField]
    public SoundSpecifier? PowerSound;

    /// <summary>
    ///     The routine buzz, between warnings.
    /// </summary>
    [DataField]
    public TimeSpan BuzzInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     How often a garbled watch crackles.
    /// </summary>
    [DataField]
    public TimeSpan CrackleInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     The click played to the holder alone while they are being irradiated, over and over, faster the harder the
    ///         radiation.
    /// </summary>
    [DataField]
    public SoundSpecifier? TickSound;

    /// <summary>
    ///     Rads per second at the holder below which the watch stays silent.
    /// </summary>
    [DataField]
    public float TickThreshold = 0.05f;

    /// <summary>
    ///     The gap between ticks at the threshold.
    /// </summary>
    [DataField]
    public TimeSpan SlowestTick = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     The shortest gap between ticks, however hard the radiation.
    /// </summary>
    [DataField]
    public TimeSpan FastestTick = TimeSpan.FromSeconds(0.1);

    /// <summary>
    ///     The gap between ticks is <see cref="SlowestTick"/> over one plus the holder's rads per second times this.
    /// </summary>
    [DataField]
    public float TickGain = 4f;

    /// <summary>
    ///     What the dial says on examine while the watch is ticking.
    /// </summary>
    [DataField]
    public LocId ExamineRacing = "ks-extraction-watch-examine-racing";

    /// <summary>
    ///     The holder is being irradiated and the watch is ticking. Only the server knows the holder's radiation
    ///         (its receiver is not networked), so the ticks themselves cannot be predicted; this is for the examine
    ///         text.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Racing;

    /// <summary>
    ///     What the rule's raids are doing, as the server last saw it.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public KsRaidWatchPhase Phase;

    /// <summary>
    ///     When the open raid is purged. Not an <c>AutoPausedField</c>: it is the rule's time, not this entity's, and
    ///         the rule does not wait for a paused watch.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public TimeSpan EndTime;

    /// <summary>
    ///     The open raid's remaining-time marks, longest first: a warning is due as the time left reaches one. Empty
    ///         while no raid is open.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<TimeSpan> Warnings = new();

    /// <summary>
    ///     When the routine buzz is next due, as the server schedules it: an interval after the raid starts, after the
    ///         last buzz, or after a due time that found the holder off the raid map.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextBuzz;

    /// <summary>
    ///     The open raid's map, where the routine buzz is heard; null while no raid is open.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public EntityUid? RaidMapUid;

    /// <summary>
    ///     The holder is out in raw bluespace: the dial reads nonsense.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public bool Garbled;
}

[Serializable, NetSerializable]
public enum KsRaidWatchPhase : byte
{
    /// <summary>
    ///     No raid is open.
    /// </summary>
    Idle,

    /// <summary>
    ///     A raid is open and counting down to <see cref="KsRaidWatchComponent.EndTime"/>.
    /// </summary>
    Active,

    /// <summary>
    ///     The open raid has timed out and is being purged.
    /// </summary>
    Purging,
}
