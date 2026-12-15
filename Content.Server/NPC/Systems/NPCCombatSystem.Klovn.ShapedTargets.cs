// KS14: added in this fork
using System.Numerics;
using Content.Server._KS14.NPC.TargetShape;
using Content.Server.NPC.Components;
using Robust.Shared.Map;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Vehicles as ranged and melee targets. A hull reaches tiles past its middle, and a wall corner or window frame can hide that
///         middle with most of the hull in plain view. Sight and line of fire already go by any part of it
///         (<see cref="NpcTargetShapeSystem"/>); this has the shot go at a part a round gets to, rather than into whatever
///         hides the middle. In melee, a hull is in reach by its nearest part, and is walked up to beside it, not to its
///         middle, which is under it.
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

    /// <summary>
    ///     How often a melee NPC checks that the spot it is going to beside a vehicle (<see cref="KsGetMeleeSteerCoordinates"/>)
    ///         is still free.
    /// </summary>
    private static readonly TimeSpan ApproachCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How far <paramref name="uid"/> is from <paramref name="targetUid"/> for a swing: to a vehicle's nearest part, as the
    ///         swing itself measures it (<c>MeleeWeaponSystem.InRange</c>), rather than <paramref name="distance"/>, the
    ///         distance between the two middles, which is all it is for anything else.
    /// </summary>
    private float KsGetMeleeDistance(EntityUid uid, EntityUid targetUid, float distance)
    {
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return distance;

        // From where the NPC stands as the vehicle sees it, across a wrapping planet's seam if that is nearer.
        var position = _ksPlanetWrap.NearestImage(_transform.GetMapCoordinates(targetUid), _transform.GetMapCoordinates(uid)).Position;
        return _npcTargetShapeSystem.GetDistance(targetUid, position);
    }

    /// <summary>
    ///     Where a melee NPC steers to: <paramref name="component"/>'s target itself, or for a vehicle, a free spot beside its
    ///         hull nearest the NPC (<see cref="NpcTargetShapeSystem.TryGetApproachOffset"/>), which follows the hull. The spot
    ///         is kept while it stays free, so the path to it is not asked for again every tick; with none free, the middle,
    ///         as before.
    /// </summary>
    private EntityCoordinates KsGetMeleeSteerCoordinates(EntityUid uid, NPCMeleeCombatComponent component)
    {
        var targetUid = component.Target;
        if (!_npcTargetShapeSystem.HasShape(targetUid))
            return new EntityCoordinates(targetUid, Vector2.Zero);

        var now = _timing.CurTime;
        if (component.KsApproachTarget != targetUid ||
            now >= component.KsApproachCheckAt &&
            (component.KsApproachOffset is not { } kept || !_npcTargetShapeSystem.IsApproachOffsetFree(targetUid, kept)))
        {
            component.KsApproachTarget = targetUid;
            component.KsApproachOffset = _npcTargetShapeSystem.TryGetApproachOffset(targetUid, _transform.GetWorldPosition(uid), out var offset)
                ? offset
                : null;
            component.KsApproachCheckAt = now + ApproachCheckInterval;
        }
        else if (now >= component.KsApproachCheckAt)
        {
            component.KsApproachCheckAt = now + ApproachCheckInterval;
        }

        return new EntityCoordinates(targetUid, component.KsApproachOffset ?? Vector2.Zero);
    }
}
