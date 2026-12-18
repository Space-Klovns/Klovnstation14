namespace Content.Shared.Tools.Components;

public sealed partial class ToolComponent
{
    /// <summary>
    ///     KS14: play <see cref="UseSound"/> as the work starts rather than when it's done, such as surgical tools.
    /// </summary>
    [DataField]
    public bool KsSoundOnStart;

    /// <summary>
    ///     KS14: every use finishes at once, ignoring the delay and <see cref="SpeedModifier"/>, such as the power drill.
    /// </summary>
    [DataField]
    public bool KsInstant;
}
