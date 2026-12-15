using Content.Server._KS14.NPC.Utility;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Storage;

/// <summary>
///     Keeps what NPCs believe about storages (<see cref="NpcStorageUserComponent"/>).
/// </summary>
public sealed partial class NpcStorageSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private EntityQuery<NpcStorageUserComponent> _storageUserQuery = default!;

    /// <summary>
    ///     Whether <paramref name="npcUid"/> found <paramref name="storageUid"/> would not open for it lately.
    /// </summary>
    public bool IsNoGo(EntityUid npcUid, EntityUid storageUid)
    {
        return _storageUserQuery.TryComp(npcUid, out var storageUserComponent) &&
            NpcExpiringMap.IsLive(storageUserComponent.NoGoStorages, storageUid, _gameTiming.CurTime);
    }

    /// <summary>
    ///     <paramref name="npcUid"/> tried <paramref name="storageUid"/>, believing it could open it, and it would not.
    /// </summary>
    public void ReportRefused(EntityUid npcUid, EntityUid storageUid)
    {
        var storageUserComponent = EnsureComp<NpcStorageUserComponent>(npcUid);
        var now = _gameTiming.CurTime;
        NpcExpiringMap.PruneExpired(storageUserComponent.NoGoStorages, now);
        storageUserComponent.NoGoStorages[storageUid] = now + storageUserComponent.ForgetAfter;
    }

    /// <summary>
    ///     <paramref name="npcUid"/> saw <paramref name="storageUid"/> standing open.
    /// </summary>
    public void NoteSeenOpen(EntityUid npcUid, EntityUid storageUid)
    {
        var storageUserComponent = EnsureComp<NpcStorageUserComponent>(npcUid);
        if (storageUserComponent.SeenOpenStorages.Contains(storageUid))
            return;

        storageUserComponent.SeenOpenStorages.RemoveWhere(seenUid => !Exists(seenUid));
        storageUserComponent.SeenOpenStorages.Add(storageUid);
    }

    public bool HasSeenOpen(EntityUid npcUid, EntityUid storageUid)
    {
        return _storageUserQuery.TryComp(npcUid, out var storageUserComponent) &&
            storageUserComponent.SeenOpenStorages.Contains(storageUid);
    }
}
