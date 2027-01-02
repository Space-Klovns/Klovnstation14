using Content.Shared._KS14.Examine;
using Content.Shared.DisplacementMap;

namespace Content.Client._KS14.Examine;

/// <summary>
///     A <see cref="KsExamineReactionComponent"/> that is reacting, or did too recently to do so again.
/// </summary>
[RegisterComponent, Access(typeof(KsExamineReactionSystem))]
public sealed partial class KsExamineReactionPlaybackComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan StartTime;

    /// <summary>
    ///     When the sprite is next thrown somewhere else.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public TimeSpan NextShakeTime;

    /// <summary>
    ///     Whether the reaction's displacement is worn, with <see cref="UsualDisplacement"/> to be put back.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Displaced;

    [ViewVariables(VVAccess.ReadOnly)]
    public DisplacementData? UsualDisplacement;
}
