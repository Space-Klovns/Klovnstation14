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

    /// <summary>
    ///     The last target found in its line of fire (<see cref="TargetInLOS"/>) since it took to shooting, if any.
    /// </summary>
    [ViewVariables]
    public EntityUid? KsLastTargetInLos;

    /// <summary>
    ///     Whether its target is one it has had in its line of fire. One moving about with no shot at it yet is on its way to
    ///         one, not trading them.
    /// </summary>
    [ViewVariables]
    public bool KsHasHadShot => KsLastTargetInLos == Target;
}
