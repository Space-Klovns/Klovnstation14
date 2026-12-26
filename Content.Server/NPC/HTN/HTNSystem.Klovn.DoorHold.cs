using Content.Server._KS14.NPC.Doors;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;

namespace Content.Server.NPC.HTN;

public sealed partial class HTNSystem
{
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;

    /// <summary>
    ///     Whether the running plan waits where it is, because the move it is on is forcing a door in the way: a move that
    ///         ended now, done, failed or with its preconditions gone, would take the pry with it, and the next plan starts it over.
    ///         A better plan still replaces this one. See <see cref="NpcDoorSystem.HoldsPlan"/>.
    /// </summary>
    private bool KsIsHeldAtDoor(HTNComponent component)
    {
        return component.Plan?.CurrentOperator is MoveToOperator &&
            _npcDoorSystem.HoldsPlan(component.Blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}
