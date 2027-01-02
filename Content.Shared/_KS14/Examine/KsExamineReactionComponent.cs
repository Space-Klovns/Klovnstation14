using Content.Shared.DisplacementMap;
using Robust.Shared.Audio;

namespace Content.Shared._KS14.Examine;

/// <summary>
///     Reacts to being examined, for whoever examined it and nobody else: the server is never told. It is shared only so
///         that prototypes carrying it load there.
/// </summary>
[RegisterComponent]
public sealed partial class KsExamineReactionComponent : Component
{
    /// <summary>
    ///     How long it shakes, and wears <see cref="Displacement"/>.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How long after one reaction begins the next can. One that is still going on is never cut short, whatever this is.
    /// </summary>
    [DataField]
    public TimeSpan Cooldown = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How far its sprite is thrown each way, in tiles, dying down over <see cref="Duration"/>. Zero to stay still.
    /// </summary>
    [DataField]
    public float Shake;

    /// <summary>
    ///     How long the sprite stays where it was thrown.
    /// </summary>
    [DataField]
    public TimeSpan ShakeInterval = TimeSpan.FromSeconds(0.05);

    /// <summary>
    ///     Played where it stands.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;

    /// <summary>
    ///     Worn in place of the usual displacement of its <c>CloneLocalVisuals</c>, if it has one.
    /// </summary>
    [DataField]
    public DisplacementData? Displacement;

    /// <summary>
    ///     How long after being examined it fades away for good; leave time to read the description. Only something this
    ///         client spawned for itself can. Null to stay.
    /// </summary>
    [DataField]
    public TimeSpan? VanishAfter;
}
