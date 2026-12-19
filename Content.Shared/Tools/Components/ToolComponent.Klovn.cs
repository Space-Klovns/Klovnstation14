using Robust.Shared.Audio;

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

    /// <summary>
    ///     KS14: played as a long use starts (<see cref="Systems.SharedToolSystem.KsOperatingSoundMinimumDelay"/> or more),
    ///         so prying out a plate or cutting through a grille isn't silent until the click at the end.
    /// </summary>
    [DataField]
    public SoundSpecifier? KsOperatingSound;
}
