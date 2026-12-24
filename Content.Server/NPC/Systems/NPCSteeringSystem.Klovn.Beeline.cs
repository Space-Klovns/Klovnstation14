using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Whether a straight walk somewhere is a walk at all, for steering's beeline and for anything that would send an NPC
///         straight at something.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    /// <summary>
    ///     Whether <paramref name="uid"/> could walk in a straight line to <paramref name="coordinates"/>, up to
    ///         <paramref name="distance"/> away: nothing anchored it collides with stands in between (glass, a railing, a
    ///         table, a field), nor a parked vehicle or other body over several tiles, and it crosses no danger it would
    ///         never walk into. Mobs don't count: they move. Nor does
    ///         whatever the coordinates are on: a goal anchored itself - a door, a machine - is not in its own way.
    /// </summary>
    /// <remarks>
    ///     Sight says nothing about this: a hostile seen through a window is no nearer for it.
    /// </remarks>
    public bool KsIsStraightWalkClear(EntityUid uid, EntityCoordinates coordinates, float distance)
    {
        _ksBeelineGoalUid = coordinates.EntityId;

        if (!TryComp<PhysicsComponent>(uid, out var physicsComponent) ||
            !_interaction.InRangeUnobstructed(uid,
                coordinates,
                distance + 0.1f,
                (CollisionGroup) physicsComponent.CollisionMask,
                _ksIsLoose))
            return false;

        // Nor an armed tesla gate, which no ray sees: it is no wall, only certain death.
        return !_pathfindingSystem.CrossesAvoidedDanger(uid, Transform(uid).Coordinates, coordinates, onlyImpassable: true);
    }
}
