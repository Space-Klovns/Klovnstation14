using Content.Shared._KS14.Sprite;

namespace Content.Client._KS14.Sprite;

/// <summary>
///     On a sprite partway through a <see cref="KsSpriteTransition"/> on this client.
/// </summary>
[RegisterComponent, Access(typeof(KsSpriteTransitionSystem))]
public sealed partial class KsSpriteTransitionComponent : Component
{
    [ViewVariables]
    public KsSpriteTransition Transition = new();

    /// <summary>
    ///     Whether this is an arrival, which ends at the normal look. Otherwise it is a departing client-side copy,
    ///         deleted when it ends.
    /// </summary>
    [ViewVariables]
    public bool Arriving;

    [ViewVariables]
    public TimeSpan Elapsed;

    /// <summary>
    ///     The departing copy's alpha as it was made.
    /// </summary>
    [ViewVariables]
    public float BaseAlpha;
}

/// <summary>
///     On a sprite whose moves this client predicted and showed: how long it still expects the server to tell it of
///         each, so as not to show it again.
/// </summary>
[RegisterComponent, Access(typeof(KsSpriteTransitionSystem))]
public sealed partial class KsPredictedSpriteTransitionComponent : Component
{
    /// <summary>
    ///     When each gives up, in <see cref="Robust.Shared.Timing.IGameTiming.RealTime"/>.
    /// </summary>
    [ViewVariables]
    public List<TimeSpan> EchoDeadlines = new();
}
