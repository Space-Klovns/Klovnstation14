using Content.Shared._KS14.Extraction.Missions;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Missions;

/// <summary>
///     Posts one kind of mission when a raid starts. Data only, in the rule's <see cref="KsRaidMissionLedgerComponent"/>:
///         a new kind of mission is a generator class, an objective class and a system that claims it.
/// </summary>
[ImplicitDataDefinitionForInheritors]
public abstract partial class KsRaidMissionGenerator
{
    /// <summary>
    ///     Adds the missions to post to <paramref name="output"/>. The raid is already stamped and populated.
    /// </summary>
    public abstract void Generate(in KsRaidMissionGenerationArgs args, List<KsRaidMissionEntry> output);
}

/// <param name="RaidIndex">The raid's place in its rule's run; repeats across rules and re-rolls.</param>
/// <param name="RaidStamp">The raid's identity, unique for the server's lifetime: what its loot is stamped with.</param>
/// <param name="Previous">What was posted before, to avoid repeating it. Empty for the first raid.</param>
public readonly record struct KsRaidMissionGenerationArgs(
    IEntityManager EntityManager,
    EntityUid RaidMapUid,
    int RaidIndex,
    int RaidStamp,
    IReadOnlyList<KsRaidMissionEntry> Previous,
    IRobustRandom Random);
