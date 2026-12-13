using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     A sound that runs for as long as something is on: an optional start clip, an optional loop and an optional
///         end clip. Turned on and off per entity with <see cref="KsSharedContinuousSoundSystem.SetActive"/>; each
///         client sequences the clips itself.
/// </summary>
[Prototype]
public sealed partial class KsContinuousSoundPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     Played once when the sound turns on.
    /// </summary>
    [DataField]
    public SoundSpecifier? Start;

    /// <summary>
    ///     Played after <see cref="Start"/> for as long as the sound is on. Always looped, whatever its params say.
    /// </summary>
    [DataField]
    public SoundSpecifier? Loop;

    /// <summary>
    ///     Played once when the sound turns off.
    /// </summary>
    [DataField]
    public SoundSpecifier? End;

    /// <summary>
    ///     Applied under each clip's own params: volumes add, and any other field a clip leaves at its default
    ///         comes from here.
    /// </summary>
    [DataField]
    public AudioParams Params = AudioParams.Default;

    /// <summary>
    ///     How long before <see cref="Start"/> ends the loop begins. A small overlap hides the gap between them.
    /// </summary>
    [DataField]
    public TimeSpan LoopLead = TimeSpan.Zero;

    /// <summary>
    ///     What turning off does while <see cref="Start"/> is still playing.
    /// </summary>
    [DataField]
    public KsContinuousSoundStopDuringStart StopDuringStart = KsContinuousSoundStopDuringStart.Cut;

    /// <summary>
    ///     Whether the loop stops the moment <see cref="End"/> begins. If not, it fades out over
    ///         <see cref="FadeOut"/> underneath it.
    /// </summary>
    [DataField]
    public bool EndCutsLoop = true;

    /// <summary>
    ///     How long the loop takes to fade in when there is no <see cref="Start"/>.
    /// </summary>
    [DataField]
    public TimeSpan FadeIn = TimeSpan.Zero;

    /// <summary>
    ///     How long the start or loop takes to fade out when the sound stops with no <see cref="End"/>, or under
    ///         the end clip when <see cref="EndCutsLoop"/> is off.
    /// </summary>
    [DataField]
    public TimeSpan FadeOut = TimeSpan.Zero;

    /// <summary>
    ///     A change a client hears about less than this long after it happened plays from the top, as if it were
    ///         heard at once; an older one is joined part way through.
    /// </summary>
    [DataField]
    public TimeSpan FreshWindow = TimeSpan.FromSeconds(0.5);
}

public enum KsContinuousSoundStopDuringStart : byte
{
    /// <summary>
    ///     The start clip stops and the end clip plays at once.
    /// </summary>
    Cut,

    /// <summary>
    ///     The start clip plays to its end, then the end clip plays. The loop never starts.
    /// </summary>
    Finish,
}
