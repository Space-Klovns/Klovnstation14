using Content.Server.NPC;

namespace Content.Server._KS14.Procedural;

internal static partial class KsProcgenNativeCollectionStorage
{
    private static KsProcgenCollectionReadStatus BlackboardEntry(NPCBlackboard blackboard, object key,
        KsProcgenReferenceReadbackWork work, out object? value)
    {
        value = null;
        if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
        if (key is not string name || blackboard.ReadOnly) return KsProcgenCollectionReadStatus.Unsupported;
        foreach (var entry in blackboard)
        {
            if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
            if (!string.Equals(entry.Key, name, StringComparison.Ordinal)) continue;
            value = entry.Value;
            return KsProcgenCollectionReadStatus.Found;
        }
        // Never consult GetValueOrDefault: its global fallback table is not authored storage.
        return KsProcgenCollectionReadStatus.Missing;
    }

    internal static KsProcgenCollectionReadStatus BlackboardCount(NPCBlackboard blackboard,
        KsProcgenReferenceReadbackWork work, out int count, EntityUid? ownerUid = null)
    {
        count = 0;
        if (blackboard.ReadOnly) return KsProcgenCollectionReadStatus.Unsupported;
        foreach (var entry in blackboard)
        {
            if (!work.Spend()) return KsProcgenCollectionReadStatus.BudgetExceeded;
            if (!KsProcgenBlackboardSchema.AuthoredKey(entry.Key))
            {
                if (ownerUid == null || entry.Value is not EntityUid actualOwnerUid || actualOwnerUid != ownerUid.Value)
                    return KsProcgenCollectionReadStatus.Missing;
                continue;
            }
            count++;
        }
        return KsProcgenCollectionReadStatus.Found;
    }
}
