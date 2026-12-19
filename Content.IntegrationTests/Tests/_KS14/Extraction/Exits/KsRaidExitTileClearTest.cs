#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     Nothing loose that stops a mob is left on an exit's tile: the layout picks the tile by what is anchored on it, and
///         the dungeon's maps leave furniture about (a water cooler on the first exit of the test theme's seed 28, when this
///         was written), which blocked every reach to the point from any side. Raids of the test theme from a run of seeds.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidGenerationJob))]
public sealed class KsRaidExitTileClearTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Seeds 1 to this: enough that the dungeon's furniture lands on an exit in some of them.
    /// </summary>
    private const int SeedCount = 30;

    [Test]
    public async Task NoLooseBlockerIsLeftOnAnExit()
    {
        var themes = KsRaidTestHelpers.GetRuleThemes(Pair, _rule);
        var raidsToMake = Enumerable.Range(1, SeedCount).SelectMany(seed => themes.Select(theme => (theme, seed))).ToList();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, raidsToMake);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        var problems = new List<string>();
        for (var raid = 0; raid < raidsToMake.Count; raid++)
        {
            var (theme, seed) = raidsToMake[raid];
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SComp<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(raid), $"{theme.ID} seed {seed}: the raid could not be made");
                var raidMap = SComp<KsRaidMapComponent>(rule.RaidMapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                foreach (var tile in raidMap.ExtractionTiles)
                {
                    foreach (var blocker in FindLooseBlockers(grid, tile))
                    {
                        problems.Add($"{theme.ID} seed {seed}: {SEntMan.ToPrettyString(blocker)} on the exit at {tile}");
                    }
                }
            });

            await Server.WaitPost(() => ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raidsToMake.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }

        Assert.That(problems, Is.Empty, "something loose that stops a mob sits on an exit");
    }

    /// <summary>
    ///     What on <paramref name="tile"/> is unanchored, solid, and stops a mob (not a mob itself).
    /// </summary>
    private IEnumerable<EntityUid> FindLooseBlockers(Entity<MapGridComponent> grid, Robust.Shared.Maths.Vector2i tile)
    {
        var found = new HashSet<EntityUid>();
        Server.System<EntityLookupSystem>().GetLocalEntitiesIntersecting(grid.Owner, tile, found, gridComp: grid.Comp,
            flags: LookupFlags.Uncontained | LookupFlags.Dynamic | LookupFlags.Sundries);

        return found.Where(uid =>
            SEntMan.TryGetComponent<PhysicsComponent>(uid, out var physicsComponent) &&
            physicsComponent.CanCollide &&
            physicsComponent.Hard &&
            (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) != 0 &&
            !SComp<TransformComponent>(uid).Anchored &&
            !SEntMan.HasComponent<MobStateComponent>(uid)).ToList();
    }
}
