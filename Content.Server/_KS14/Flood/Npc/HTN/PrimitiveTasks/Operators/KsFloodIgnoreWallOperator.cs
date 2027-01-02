using Content.Server.NPC;
using Content.Server._KS14.Flood.Npc.Abilities;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;

namespace Content.Server._KS14.Flood.Npc.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Gives up for a while on a wall there is no way to.
/// </summary>
public sealed partial class KsFloodIgnoreWallOperator : KsInstantOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private KsFloodWallConversionSystem _wallConversionSystem = default!;

    /// <summary>
    /// Blackboard key holding the wall.
    /// </summary>
    [DataField(required: true)]
    public string TargetKey = default!;

    protected override void OnStartup(EntityUid ownerUid, NPCBlackboard blackboard)
    {
        if (blackboard.TryGetValue<EntityUid>(TargetKey, out var wallUid, _entityManager))
            _wallConversionSystem.IgnoreWall(ownerUid, wallUid);
    }
}
