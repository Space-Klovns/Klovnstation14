using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Storage;
using Content.Server.NPC;
using Content.Server.NPC.Queries.Considerations;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Lock;
using Content.Shared.Storage.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Queries.Considerations;

/// <summary>
///     Whether the owner believes it can get the target out of the locker or crate it lies in, going by what it can tell
///         by looking and not by what the locker would really do: 1 for a target that is not in a storage at all, or in
///         one standing open; 0 for one in a storage that is welded, that fooled it lately (<see cref="NpcStorageSystem"/>),
///         or that it has no reason to think holds a weapon. A shut storage holds one as far as it knows if it advertises
///         it (an access reader that lists <see cref="WeaponAccess"/>, or passing <see cref="Whitelist"/>) or it has seen
///         it open. A locked one is believed openable only if the access it was built to ask for is access the owner has
///         (<see cref="NpcDoorSystem.HasAdvertisedAccess"/>), whatever it has been changed to since.
///     <para>
///         A storage standing open when this is asked is noted as seen open: the gun inside is in plain sight.
///     </para>
/// </summary>
public sealed partial class KsTargetStorageBelievedOpenableCon : UtilityConsideration
{
    [Dependency] private AccessReaderSystem _accessReaderSystem = default!;
    [Dependency] private EntityWhitelistSystem _entityWhitelistSystem = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcStorageSystem _npcStorageSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private WeldableSystem _weldableSystem = default!;

    /// <summary>
    ///     Access levels that mark a storage as an armoury: a locker that asks for any of them is believed to hold weapons.
    /// </summary>
    [DataField]
    public List<ProtoId<AccessLevelPrototype>> WeaponAccess = new();

    /// <summary>
    ///     Storages that pass this are believed to hold weapons too.
    /// </summary>
    [DataField]
    public EntityWhitelist? Whitelist;

    public override float GetScore(NPCBlackboard blackboard, EntityUid ownerUid, EntityUid targetUid)
    {
        if (!_containerSystem.TryGetContainingContainer(targetUid, out var container) ||
            !EntityManager.TryGetComponent<EntityStorageComponent>(container.Owner, out var storageComponent))
            return 1f;

        var storageUid = container.Owner;
        if (_npcStorageSystem.IsNoGo(ownerUid, storageUid))
            return 0f;

        if (storageComponent.Open)
        {
            _npcStorageSystem.NoteSeenOpen(ownerUid, storageUid);
            return 1f;
        }

        // Never tried: nothing it carries opens a weld, and with no gun it cannot shoot it open (search.yml does, for a hostile inside).
        if (_weldableSystem.IsWelded(storageUid))
            return 0f;

        if (!_npcStorageSystem.HasSeenOpen(ownerUid, storageUid) && !AdvertisesWeapons(storageUid))
            return 0f;

        if (!EntityManager.TryGetComponent<LockComponent>(storageUid, out var lockComponent) || !lockComponent.Locked)
            return 1f;

        return _npcDoorSystem.RequiresAccess(storageUid) && _npcDoorSystem.HasAdvertisedAccess(ownerUid, storageUid)
            ? 1f
            : 0f;
    }

    private bool AdvertisesWeapons(EntityUid storageUid)
    {
        if (Whitelist != null && _entityWhitelistSystem.IsWhitelistPass(Whitelist, storageUid))
            return true;

        if (!_accessReaderSystem.GetMainAccessReader(storageUid, out var readerEntity))
            return false;

        foreach (var list in NpcDoorSystem.GetAdvertisedLists(readerEntity.Value.Comp))
        {
            foreach (var level in WeaponAccess)
            {
                if (list.Contains(level))
                    return true;
            }
        }

        return false;
    }
}
