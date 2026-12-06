using System.Numerics;

namespace Content.Server.NPC.Components;

public sealed partial class NPCRangedCombatComponent
{
    /// <summary>
    ///     The vehicle <see cref="KsShapeAimOffset"/> was worked out for: see <c>NPCCombatSystem.KsAimAtReachablePart</c>.
    /// </summary>
    [ViewVariables]
    public EntityUid KsShapeAimTarget;

    /// <summary>
    ///     Where on <see cref="KsShapeAimTarget"/>'s hull to shoot, in the hull's own frame: the first part of it a round
    ///         gets to, its middle unless that is hidden.
    /// </summary>
    [ViewVariables]
    public Vector2 KsShapeAimOffset;

    /// <summary>
    ///     When <see cref="KsShapeAimOffset"/> is next worked out again.
    /// </summary>
    [ViewVariables]
    public TimeSpan KsShapeAimCheckAt;
}
