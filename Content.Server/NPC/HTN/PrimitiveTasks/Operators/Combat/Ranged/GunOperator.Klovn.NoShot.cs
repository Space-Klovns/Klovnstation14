using Content.Server.NPC.Components;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators.Combat.Ranged;

public sealed partial class GunOperator
{
    [Dependency] private SharedTransformSystem _ksTransformSystem = default!;

    /// <summary>
    ///     How far it must get from where it began standing for it to count as going somewhere.
    /// </summary>
    private const float KsStillDistance = 0.75f;

    /// <summary>
    ///     Seconds it may stand with no line of fire to its target (<see cref="CombatStatus.NotInSight"/>) and nowhere it is
    ///         walking to, before the task fails; 0 for never. Without it, a target that steps behind glass once the NPC has
    ///         come close enough to shoot leaves it standing there, seeing the target and doing nothing, for as long as it
    ///         can see it: what got it in range has finished, and a replan finds the same plan, which never replaces the
    ///         running one. Failing lets the plan be made again from where things stand: a walk round to a shot, or
    ///         something else. Not while it gets somewhere, to a firing spot, say, that has the shot it has not: by where it
    ///         is, not what its steering says, which can be "moving" along a path it makes no way on.
    /// </summary>
    [DataField("ksGiveUpWithoutShot")]
    public float KsGiveUpWithoutShot;

    /// <summary>
    ///     Counts how long <paramref name="combat"/> has gone with no shot without getting anywhere; reset by a shot, or by
    ///         getting <see cref="KsStillDistance"/> from where it began standing.
    /// </summary>
    private void KsNoteShot(EntityUid owner, NPCRangedCombatComponent combat, float frameTime)
    {
        if (KsGiveUpWithoutShot <= 0f)
            return;

        var position = _ksTransformSystem.GetWorldPosition(owner);
        if (combat.Status != CombatStatus.NotInSight ||
            combat.KsStillWithoutShotTime <= 0f ||
            (position - combat.KsStillWithoutShotPosition).LengthSquared() > KsStillDistance * KsStillDistance)
        {
            combat.KsStillWithoutShotTime = combat.Status == CombatStatus.NotInSight ? frameTime : 0f;
            combat.KsStillWithoutShotPosition = position;
            return;
        }

        combat.KsStillWithoutShotTime += frameTime;
    }

    /// <summary>
    ///     Whether it has stood with no shot and nowhere to go for <see cref="KsGiveUpWithoutShot"/>.
    /// </summary>
    private bool KsGivesUpWithoutShot(NPCRangedCombatComponent combat)
    {
        return KsGiveUpWithoutShot > 0f && combat.KsStillWithoutShotTime >= KsGiveUpWithoutShot;
    }
}
