using Content.Server._KS14.NPC.Doors;
using Content.Server.NPC;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Doors;

/// <summary>
///     Met while the owner is forcing a door (<see cref="NpcDoorSystem.IsBreaching(EntityUid)"/>). Inverted, it keeps a
///         branch from replacing a pry under way, which would throw the pry away and leave the squad waiting at the door.
/// </summary>
/// <example>
///     <code>
///     - !type:BreachingPrecondition # a pry under way is not cut short for this
///       invert: true
///     </code>
/// </example>
public sealed partial class BreachingPrecondition : KsInvertiblePrecondition
{
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;

    /// <summary>
    ///     Not met while the breach is under threat (<see cref="NpcDoorSystem.IsBreachUnderThreat"/>): hurt just now, or a
    ///         hostile close. Inverted, the branch then may cut it short, as a fight should.
    /// </summary>
    [DataField]
    public bool ExceptUnderThreat;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        var ownerUid = blackboard.GetOwner();
        return _npcDoorSystem.IsBreaching(ownerUid) &&
            !(ExceptUnderThreat && _npcDoorSystem.IsBreachUnderThreat(ownerUid));
    }
}
