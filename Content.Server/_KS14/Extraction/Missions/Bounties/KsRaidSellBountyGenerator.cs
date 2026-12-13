using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Missions.Bounties;

/// <summary>
///     Posts sell-item bounties on things that are on the raid's map: uniformly among the prototypes of its stamped
///         loot that are worth the chase and not blacklisted, none twice, and none of the last list while there are
///         enough others.
/// </summary>
public sealed partial class KsRaidSellBountyGenerator : KsRaidMissionGenerator
{
    [DataField]
    public int Count = 3;

    /// <summary>
    ///     The least a unit must be worth (a bounty pays double that): below it a bounty is not a goal.
    /// </summary>
    [DataField]
    public double MinUnitPrice;

    /// <summary>
    ///     What is never wanted: things with a use of their own.
    /// </summary>
    [DataField]
    public EntityWhitelist? Blacklist;

    [DataField(required: true)]
    public KsRaidMissionReward Reward = default!;

    /// <summary>
    ///     The chance that a posted bounty pays <see cref="PremiumReward"/> instead of <see cref="Reward"/>. Rolled
    ///         once per bounty, which stays one of <see cref="Count"/>. Without a premium reward there is no roll.
    /// </summary>
    [DataField]
    public float PremiumChance = 0.1f;

    [DataField]
    public KsRaidMissionReward? PremiumReward;

    /// <summary>
    ///     Leave out last raid's items, when enough others remain to post <see cref="Count"/>.
    /// </summary>
    [DataField]
    public bool AvoidRepeats = true;

    public override void Generate(in KsRaidMissionGenerationArgs args, List<KsRaidMissionEntry> output)
    {
        var candidates = CollectCandidates(args);

        if (AvoidRepeats)
            DropPrevious(args.Previous, candidates);

        for (var posted = 0; posted < Count && candidates.Count > 0; posted++)
        {
            var item = args.Random.PickAndTake(candidates);
            output.Add(new KsRaidMissionEntry(
                new KsRaidSellItemObjective { Item = item, RaidStamp = args.RaidStamp },
                PremiumReward != null && args.Random.Prob(PremiumChance) ? PremiumReward : Reward,
                Policy));
        }
    }

    /// <summary>
    ///     The prototypes of the loot stamped in this raid and lying on its map, inside containers too.
    /// </summary>
    private List<EntProtoId> CollectCandidates(in KsRaidMissionGenerationArgs args)
    {
        var entityManager = args.EntityManager;
        var whitelistSystem = entityManager.System<EntityWhitelistSystem>();
        var candidates = new HashSet<EntProtoId>();
        var rejected = new HashSet<EntProtoId>();

        var query = entityManager.EntityQueryEnumerator<KsRaidLootComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var lootComponent, out var transformComponent, out var metaData))
        {
            if (transformComponent.MapUid != args.RaidMapUid
                || lootComponent.RaidStamp != args.RaidStamp
                || lootComponent.LootUnits <= 0
                || lootComponent.UnitPrice < MinUnitPrice
                || metaData.EntityPrototype is not { } prototype)
            {
                continue;
            }

            if (candidates.Contains(prototype.ID) || rejected.Contains(prototype.ID))
                continue;

            if (whitelistSystem.IsWhitelistPass(Blacklist, uid))
                rejected.Add(prototype.ID);
            else
                candidates.Add(prototype.ID);
        }

        // A set has no order the seed controls: sort, so one seed picks the same bounties.
        var sorted = new List<EntProtoId>(candidates);
        sorted.Sort(static (left, right) => string.CompareOrdinal(left.Id, right.Id));
        return sorted;
    }

    private void DropPrevious(IReadOnlyList<KsRaidMissionEntry> previous, List<EntProtoId> candidates)
    {
        var others = new List<EntProtoId>(candidates);
        foreach (var entry in previous)
        {
            if (entry.Objective is KsRaidSellItemObjective objective)
                others.Remove(objective.Item);
        }

        if (others.Count >= Count)
        {
            candidates.Clear();
            candidates.AddRange(others);
        }
    }
}
