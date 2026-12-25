namespace Content.Server._KS14.NPC.Squad;

/// <summary>
///     Who holds something believed about an entity - a refusal, a warning - that a squad shares and nobody else does:
///         squads, and NPCs that had no squad when they came to hold it. Kept in a component on the entity it is about.
///         Whoever owns that component drops holders that are gone, on <see cref="NpcSquadDisbandedEvent"/> and on the
///         NPC's own shutdown.
/// </summary>
public sealed class NpcSquadKnowers
{
    private readonly HashSet<EntityUid> _holders = new();

    public bool IsEmpty => _holders.Count == 0;

    /// <summary>
    ///     Has <paramref name="npcUid"/>'s squad, or itself with no squad, hold it.
    /// </summary>
    public void Add(NpcSquadSystem squadSystem, EntityUid npcUid)
    {
        _holders.Add(squadSystem.GetSquadOrSelf(npcUid));
    }

    /// <summary>
    ///     Whether <paramref name="npcUid"/> holds it: by itself, having come to it alone, or with its squad.
    /// </summary>
    public bool Includes(NpcSquadSystem squadSystem, EntityUid npcUid)
    {
        return _holders.Contains(npcUid) || _holders.Contains(squadSystem.GetSquadOrSelf(npcUid));
    }

    /// <returns>Whether <paramref name="holderUid"/>, a squad or an NPC, was holding it.</returns>
    public bool Remove(EntityUid holderUid)
    {
        return _holders.Remove(holderUid);
    }

    public void Clear()
    {
        _holders.Clear();
    }
}
