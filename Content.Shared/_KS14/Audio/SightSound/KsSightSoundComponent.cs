using Robust.Shared.Audio;

namespace Content.Shared._KS14.Audio.SightSound;

/// <summary>
///     A client hears <see cref="Sound"/> looping while its player has line of sight to this entity.
/// </summary>
/// <remarks>
///     Not networked: put it in the prototype. Added or removed on the server at runtime, the client never hears of it.
/// </remarks>
[RegisterComponent]
public sealed partial class KsSightSoundComponent : Component
{
    /// <summary>
    ///     Looped, and not positional. Entities sharing a sound share one stream.
    /// </summary>
    [DataField(required: true)]
    public SoundSpecifier Sound = default!;

    /// <summary>
    ///     How far away this can be and still be in sight, in tiles.
    /// </summary>
    [DataField]
    public float Range = 20f;

    /// <summary>
    ///     How long the sound takes to die away once out of sight, or once the entity is gone.
    /// </summary>
    [DataField]
    public TimeSpan FadeOut = TimeSpan.FromSeconds(0.3);
}
