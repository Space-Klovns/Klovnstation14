using Content.Server._KS14.NPC.Storage;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Interactions;

/// <summary>
///     Opens the storage the entity at <see cref="TargetKey"/> - any item it is walking to - lies in, unlocking it first
///         if it is locked: a target not in a storage, or in one standing open, is left alone and the operator finishes. A
///         storage that will not open for it, though it set out believing it would (its access has changed since the
///         locker was built, say), is remembered as a no-go (<see cref="NpcStorageSystem"/>) and the operator fails, so
///         the plan is dropped and the next one picks something else. Out of reach, it fails without blaming the storage.
/// </summary>
/// <remarks>
///     Not <see cref="OpenEntityStorageOperator"/>, which search uses too and which neither unlocks nor remembers.
/// </remarks>
public sealed partial class KsOpenGunStorageOperator : HTNOperator
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private NpcStorageSystem _npcStorageSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedEntityStorageSystem _entityStorageSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private LockSystem _lockSystem = default!;

    /// <summary>
    ///     Key of the entity whose storage is to be opened.
    /// </summary>
    [DataField(required: true)]
    public string TargetKey = default!;

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetEntity(TargetKey, _entityManager, out var targetUid) ||
            !_containerSystem.TryGetContainingContainer(targetUid, out var container) ||
            !_entityManager.TryGetComponent<EntityStorageComponent>(container.Owner, out var storageComponent) ||
            storageComponent.Open)
            return HTNOperatorStatus.Finished;

        var ownerUid = blackboard.GetOwner();
        var storageUid = container.Owner;

        if (!_interactionSystem.InRangeUnobstructed(ownerUid, storageUid))
            return HTNOperatorStatus.Failed;

        if (_lockSystem.IsLocked(storageUid) && !_lockSystem.TryUnlock(storageUid, ownerUid, skipDoAfter: true))
        {
            _npcStorageSystem.ReportRefused(ownerUid, storageUid);
            return HTNOperatorStatus.Failed;
        }

        if (!_entityStorageSystem.TryOpenStorage(ownerUid, storageUid, silent: true))
        {
            _npcStorageSystem.ReportRefused(ownerUid, storageUid);
            return HTNOperatorStatus.Failed;
        }

        return HTNOperatorStatus.Finished;
    }
}
