namespace Content.Server._KS14.NPC.Funnel;

/// <summary>
///     Settings and a cached answer for an NPC that knows a narrow corridor in a hostile's lane when it stands in one:
///         see <see cref="NpcFunnelSystem"/>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(NpcFunnelSystem))]
public sealed partial class NpcFunnelComponent : Component
{
    /// <summary>
    ///     The widest a corridor is still a funnel, in tiles across.
    /// </summary>
    [DataField]
    public int MaxWidth = 2;

    /// <summary>
    ///     How many tiles from it, towards the hostile, have to be that narrow, at most: the stretch looked at.
    /// </summary>
    [DataField]
    public float Reach = 6f;

    /// <summary>
    ///     How long it must have been in the funnel before it moves on.
    /// </summary>
    [DataField]
    public TimeSpan MinTimeInFunnel = TimeSpan.FromSeconds(1.5);

    /// <summary>
    ///     How long an answer is kept.
    /// </summary>
    [DataField]
    public TimeSpan CacheDuration = TimeSpan.FromSeconds(0.4);

    [ViewVariables]
    public EntityUid? CheckedTarget;

    [ViewVariables, AutoPausedField]
    public TimeSpan CheckedAt;

    [ViewVariables]
    public bool InFunnel;

    [ViewVariables, AutoPausedField]
    public TimeSpan InFunnelSince;
}
