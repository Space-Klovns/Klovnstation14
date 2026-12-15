using Content.Server._KS14.NPC.Recovery;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Utility;
using Content.Server.NPC;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;

namespace Content.Server._KS14.NPC.HTN.Preconditions.Squad;

/// <summary>
///     Met while at least <see cref="MinCount"/> living squadmates of the owner are within <see cref="Range"/> tiles of it.
///         Members that are down (critical, dead) or waiting for meds to work do not count, and an NPC in no squad has
///         none: a loner has nobody to use what it is about to do.
/// </summary>
public sealed partial class SquadmatesNearPrecondition : KsInvertiblePrecondition
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;

    [DataField(required: true)]
    public float Range;

    [DataField]
    public int MinCount = 1;

    protected override bool IsMetRaw(NPCBlackboard blackboard)
    {
        var ownerUid = blackboard.GetOwner();

        if (!_npcSquadSystem.TryGetSquad(ownerUid, out var squadEntity))
            return false;

        var ownerCoordinates = _transformSystem.GetMoverCoordinates(ownerUid);
        var count = 0;

        foreach (var memberUid in squadEntity.Value.Comp.Members)
        {
            if (memberUid == ownerUid ||
                !_mobStateSystem.IsAlive(memberUid) ||
                _npcRecoverySystem.IsRecovering(memberUid) ||
                !NpcCoordinates.IsWithin(ownerCoordinates, _transformSystem.GetMoverCoordinates(memberUid), Range, _entityManager, _transformSystem))
                continue;

            if (++count >= MinCount)
                return true;
        }

        return false;
    }
}
