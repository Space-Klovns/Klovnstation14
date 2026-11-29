// KS14: added in this fork
using System.Numerics;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Vehicles as ranged targets. A hull reaches tiles past its middle, and a wall corner or window frame can hide that
///         middle with most of the hull in plain view. Sight and line of fire already go by any part of it
///         (<see cref="NpcTargetShapeSystem"/>); this has the shot go at a part a round gets to, rather than into whatever
///         hides the middle.
/// </summary>
public sealed partial class NPCCombatSystem
{
    [Dependency] private NpcTargetShapeSystem _npcTargetShapeSystem = default!;

    [Dependency] private EntityQuery<NPCRangedCombatComponent> _rangedCombatQuery = default!;

    /// <summary>
    ///     How often the part of a vehicle to shoot at is worked out again: as often as the line of fire is
    ///         (<see cref="UnoccludedCooldown"/>).
    /// </summary>
    private static readonly TimeSpan ShapeAimInterval = TimeSpan.FromSeconds(UnoccludedCooldown);

    /// <summary>
    ///     Moves <paramref name="targetSpot"/>, a vehicle's middle with the lead added, onto the part of its hull a round from
    ///         <paramref name="uid"/> gets to. Its middle if a round gets there, so nothing changes for a hull in the open, nor
    ///         for anything that is not a vehicle.
    /// </summary>
    private void KsAimAtReachablePart(EntityUid uid, EntityUid targetUid, ref Vector2 targetSpot)
    {
        if (!_npcTargetShapeSystem.HasShape(targetUid) || !_rangedCombatQuery.TryComp(uid, out var rangedCombatComponent))
            return;

        var (position, rotation) = _transform.GetWorldPositionRotation(targetUid);
        var now = _timing.CurTime;
        if (rangedCombatComponent.KsShapeAimTarget != targetUid || now >= rangedCombatComponent.KsShapeAimCheckAt)
        {
            rangedCombatComponent.KsShapeAimTarget = targetUid;
            rangedCombatComponent.KsShapeAimCheckAt = now + ShapeAimInterval;
            rangedCombatComponent.KsShapeAimOffset = _npcLineOfFireSystem.TryGetReachablePoint(uid, targetUid, out var point)
                ? (-rotation).RotateVec(point - position)
                : Vector2.Zero;
        }

        targetSpot += rotation.RotateVec(rangedCombatComponent.KsShapeAimOffset);
    }
}
