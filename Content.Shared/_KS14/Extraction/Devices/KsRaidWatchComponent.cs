using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     A watch slaved to the raid's damping cycle: it buzzes whoever holds it at each warning the raid lists, and
///         tells the time left on examine. What the raid is doing is networked, so a client reads the same dial the
///         server does. The buzzing is the server's (<c>KsRaidWatchSystem</c>), as it runs from the raid's own clock.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsRaidWatchSystem))]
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
    ///     What the rule's raids are doing, as the server last saw it.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public KsRaidWatchPhase Phase;

    /// <summary>
    ///     When the open raid is purged. Not an <c>AutoPausedField</c>: it is the rule's time, not this entity's, and
    ///         the rule does not wait for a paused watch.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public TimeSpan EndTime;

    /// <summary>
    ///     The holder is out in raw bluespace: the dial reads nonsense.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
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
