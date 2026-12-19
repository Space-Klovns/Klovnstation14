using Content.Shared._KS14.Audio.ContinuousSound;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Audio.ContinuousSound;

/// <summary>
///     The audio this client is playing for an emitter's continuous sounds. Client-only, never saved or networked.
/// </summary>
[RegisterComponent]
[Access(typeof(KsContinuousSoundSystem))]
public sealed partial class KsContinuousSoundPlaybackComponent : Component
{
    [ViewVariables]
    public Dictionary<ProtoId<KsContinuousSoundPrototype>, KsContinuousSoundStreams> Sounds = new();
}

/// <summary>
///     One continuous sound's clips on one emitter.
/// </summary>
public sealed class KsContinuousSoundStreams
{
    [ViewVariables]
    public KsContinuousSoundPlayback Playback;

    [ViewVariables]
    public EntityUid? StartStream;

    [ViewVariables]
    public EntityUid? LoopStream;

    [ViewVariables]
    public EntityUid? EndStream;

    /// <summary>
    ///     Clips fading out by clip slot (start, loop, end), stopped when silent. One per slot, so starting or stopping
    ///         a clip replaces its old fade rather than leaving another copy running.
    /// </summary>
    [ViewVariables]
    public KsContinuousSoundFade?[] Fading = new KsContinuousSoundFade?[3];
}

/// <param name="Stream">The audio entity.</param>
/// <param name="From">When the fade began.</param>
/// <param name="BaseVolume">The clip's volume before the fade.</param>
public readonly record struct KsContinuousSoundFade(EntityUid Stream, TimeSpan From, float BaseVolume);
