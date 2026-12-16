using Content.Server._KS14.NPC.Doors;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Doors.Components;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Doors;

/// <summary>
///     Forces a door open with a tool (see <see cref="NpcDoorSystem.TryStartBreach"/>): the tool comes out of wherever
///         it is carried, is used, and goes back where it came from with the weapon back in hand, wielded if it was.
///         If the task is cut short by something more pressing, the breach is stopped and the tool put away all the
///         same: nobody goes through a door holding a crowbar. A door already open counts as forced.
///     <para>
///         A breach of this door cut short a moment ago (<see cref="NpcDoorSystem.InterruptBreach"/>) is not started again
///             at once: the task waits, weapon in hand, until <see cref="NpcDoorUserComponent.BreachRestartDelay"/> is up,
///             then fails, and the replan starts it.
///     </para>
/// </summary>
public sealed partial class BreachDoorOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;

    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;

    /// <summary>
    ///     The door to force.
    /// </summary>
    [DataField] public string DoorKey = "OrderTarget";

    /// <summary>
    ///     What to force it with.
    /// </summary>
    [DataField] public string ToolKey = "OrderTool";

    /// <summary>
    ///     Longest to wait for the door to open once the tool has been used, before giving up.
    /// </summary>
    [DataField] public TimeSpan Timeout = NpcDoorSystem.DefaultBreachTimeout;

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        if (blackboard.TryGetEntity(DoorKey, _entityManager, out var doorUid) &&
            blackboard.TryGetEntity(ToolKey, _entityManager, out var toolUid))
            _npcDoorSystem.TryStartBreach(blackboard.GetOwner(), doorUid, toolUid, Timeout, fromSteering: false);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetEntity(DoorKey, _entityManager, out var doorUid) ||
            !_doorQuery.TryComp(doorUid, out var doorComponent))
            return HTNOperatorStatus.Failed;

        if (doorComponent.State is DoorState.Open or DoorState.Opening)
            return HTNOperatorStatus.Finished;

        var ownerUid = blackboard.GetOwner();

        // Still at it.
        if (_npcDoorSystem.IsBreaching(ownerUid, doorUid))
            return HTNOperatorStatus.Continuing;

        // Cut short a moment ago: wait it out. Once it is up, the replan after failing starts the breach again.
        // Otherwise it has ended, with the door still shut.
        return _npcDoorSystem.IsBreachRetryPending(ownerUid, doorUid)
            ? HTNOperatorStatus.Continuing
            : HTNOperatorStatus.Failed;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);

        // Cut short by something more pressing, the door is left alone for a moment; once it is open this is only putting
        //      the tool away.
        _npcDoorSystem.InterruptBreach(blackboard.GetOwner());
    }
}
