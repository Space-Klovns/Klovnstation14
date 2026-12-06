using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Mobs.Components;

namespace Content.Server._KS14.Extraction.Population;

// The NPCs of one room: what is affordable, which entry, where, and who joins a reinforcement group.
public sealed partial class KsRaidPopulationSystem
{
    /// <summary>
    ///     The room's NPCs: entries are picked by weight from what the room's budget and the caps still allow, until
    ///         <paramref name="npcCap"/> is reached, nothing is affordable or an entry finds no room. Lazy: each entry's
    ///         tiles are taken after the entry before has spawned, so they see it. The tiles of strays standing now go
    ///         into <see cref="KsRaidPopulationRun.StrayTiles"/>.
    /// </summary>
    private IEnumerable<KsRaidSpawn> SpawnRoomNpcs(
        KsRaidPopulationRun run,
        KsRaidNpcSource source,
        KsRaidReinforcementGroup? group,
        List<Vector2i> candidates,
        int npcCap)
    {
        var npcs = 0;
        var budget = source.Budget;
        var affordable = new List<KsRaidNpcEntry>();
        while (npcs < npcCap)
        {
            var uncappedCap = npcCap - GetStillCappedPlaces(run);
            var totalWeight = CollectAffordable(run, source.Npcs, budget, npcs, uncappedCap, affordable);
            if (affordable.Count == 0)
                break;

            var chosen = PickWeighted(affordable, totalWeight, run.Random);
            var spaceLeft = chosen.MaxPerRaid == null ? uncappedCap - npcs : npcCap - npcs;
            if (!TryTakeTiles(run, candidates, Math.Min(chosen.Count, spaceLeft), out var tiles))
                break;

            // Planned either way; a reinforced zone stands only part of its plan now (entries capped per raid always
            // stand, and are never topped up).
            var keptGroup = chosen.MaxPerRaid == null ? group : null;
            var standsNow = keptGroup == null || run.Random.NextDouble() < source.Reinforcement!.OpeningFraction;

            npcs += tiles.Count;
            run.Placed[chosen.Entity] = run.Placed.GetValueOrDefault(chosen.Entity) + tiles.Count;
            if (keptGroup != null)
                keptGroup.Target += tiles.Count;

            if (standsNow)
            {
                if (source.Strays)
                    run.StrayTiles.AddRange(tiles);

                foreach (var spawn in SpawnNpcEntry(run, chosen, keptGroup, tiles))
                {
                    yield return spawn;
                }
            }

            budget -= chosen.Cost;
        }
    }

    /// <summary>
    ///     The places the capped entities may still take, which are not for the uncapped ones, if a room yet to fill,
    ///         the current one included, could take them.
    /// </summary>
    private static int GetStillCappedPlaces(KsRaidPopulationRun run)
    {
        var stillCapped = 0;
        foreach (var (entity, cap) in run.CapOfEntity)
        {
            if (run.RoomsLeftFor.GetValueOrDefault(entity) > 0)
                stillCapped += Math.Max(0, cap - run.Placed.GetValueOrDefault(entity));
        }

        return stillCapped;
    }

    /// <summary>
    ///     Fills <paramref name="affordable"/> with the <paramref name="entries"/> that fit what is left of the room's
    ///         <paramref name="budget"/> and of their cap: their own per raid, or <paramref name="uncappedCap"/> for the
    ///         rest. Their total weight, summed in order.
    /// </summary>
    private static float CollectAffordable(
        KsRaidPopulationRun run,
        List<KsRaidNpcEntry> entries,
        float budget,
        int npcs,
        int uncappedCap,
        List<KsRaidNpcEntry> affordable)
    {
        affordable.Clear();
        var totalWeight = 0f;
        foreach (var entry in entries)
        {
            if (entry.Cost <= budget
                && entry.Weight > 0f
                && entry.Count > 0
                && (entry.MaxPerRaid is { } maxPerRaid
                    ? run.Placed.GetValueOrDefault(entry.Entity) + entry.Count <= maxPerRaid
                    : npcs < uncappedCap))
            {
                affordable.Add(entry);
                totalWeight += entry.Weight;
            }
        }

        return totalWeight;
    }

    /// <summary>
    ///     One entry by weight, with one draw; the last when rounding leaves the draw past every weight.
    /// </summary>
    private static KsRaidNpcEntry PickWeighted(List<KsRaidNpcEntry> entries, float totalWeight, System.Random random)
    {
        var pick = (float) random.NextDouble() * totalWeight;
        foreach (var entry in entries)
        {
            pick -= entry.Weight;
            if (pick < 0f)
                return entry;
        }

        return entries[^1];
    }

    /// <summary>
    ///     Spawns <paramref name="chosen"/> on each of <paramref name="tiles"/>, handing each back as it is made.
    ///         A member of <paramref name="keptGroup"/>, when set, so it is counted towards the group's top-up.
    /// </summary>
    private IEnumerable<KsRaidSpawn> SpawnNpcEntry(
        KsRaidPopulationRun run,
        KsRaidNpcEntry chosen,
        KsRaidReinforcementGroup? keptGroup,
        List<Vector2i> tiles)
    {
        foreach (var tile in tiles)
        {
            var npcUid = SpawnAtPosition(chosen.Entity, _mapSystem.GridTileToLocal(run.Grid.Owner, run.Grid.Comp, tile));
            if (keptGroup != null)
                AddGroupMember(run, keptGroup, chosen, npcUid);

            yield return new KsRaidSpawn(npcUid, KsRaidSpawnKind.Npc);
        }
    }

    private void AddGroupMember(
        KsRaidPopulationRun run,
        KsRaidReinforcementGroup group,
        KsRaidNpcEntry chosen,
        EntityUid npcUid)
    {
        if (!HasComp<MobStateComponent>(npcUid))
        {
            // A spawner deletes itself: nothing to count.
            Log.Warning($"Reinforced zone entry {chosen.Entity} is not a mob, so it is not topped up.");
            group.Target--;
            return;
        }

        var memberComponent = EnsureComp<KsRaidGroupMemberComponent>(npcUid);
        memberComponent.RaidMapUid = run.RaidMapUid;
        memberComponent.Group = group.Key;
        group.Members.Add(npcUid);
    }
}
