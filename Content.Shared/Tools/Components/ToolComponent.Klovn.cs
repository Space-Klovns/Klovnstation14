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
    ///     KS14: every use finishes at once, ignoring the delay and <see cref="SpeedModifier"/>, such as screwdrivers and
    ///         the power drill.
    /// </summary>
    [DataField]
    public bool KsInstant;

    /// <summary>
    ///     KS14: played as a long use starts (<see cref="Systems.SharedToolSystem.KsOperatingSoundMinimumDelay"/> or more),
    ///         so a long job isn't silent until the <see cref="UseSound"/> at the end. Played once, not looped.
    /// </summary>
    [DataField]
    public SoundSpecifier? KsOperatingSound;
}
