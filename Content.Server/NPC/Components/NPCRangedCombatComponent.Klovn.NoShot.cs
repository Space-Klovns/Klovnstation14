using System.Numerics;

namespace Content.Server.NPC.Components;

public sealed partial class NPCRangedCombatComponent
{
    /// <summary>
    ///     How long it has stood with its target seen but not in its line of fire, without getting anywhere: see
    ///         <c>GunOperator.KsGiveUpWithoutShot</c>.
    /// </summary>
    [ViewVariables]
    public float KsStillWithoutShotTime;

    /// <summary>
    ///     Where it stood when <see cref="KsStillWithoutShotTime"/> began counting.
    /// </summary>
    [ViewVariables]
    public Vector2 KsStillWithoutShotPosition;
}
