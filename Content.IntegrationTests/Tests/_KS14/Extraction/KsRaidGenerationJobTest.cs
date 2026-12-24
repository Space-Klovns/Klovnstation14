#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.UnitTesting;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     How a raid map is made over time: the population is spread over ticks, and an attempt that throws costs only
///         that attempt. Mechanism tests, on the test themes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidGenerationJob))]
public sealed class KsRaidGenerationJobTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _crowdedRule = KsRaidTestPrototypes.Ids.CrowdedRuleId;
    private readonly EntProtoId _flakyRule = KsRaidTestPrototypes.Ids.FlakyRuleId;
    private readonly EntProtoId _npcA = KsRaidTestPrototypes.Ids.NpcAId;

    private readonly EntProtoId _scatteredRule = "KsTestExtractionRuleScattered";

    private const float GenerationCapSeconds = 120f;

    // Rooms with nothing between them, and a theme content with the few that touch.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeScattered
  dungeon: KsTestRaidConfigIsolated
  insertionCount: 1
  extractionCount: 1
  minExtractionDistance: 1
  minReachableRooms: 1
  npcSafeDistance: 0
  zones:
  - {}

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleScattered
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      seed: 1
      themes:
      - KsTestRaidThemeScattered
";

    /// <summary>
    ///     A theme that fills every free tile with NPCs spawns them a few a tick, not all in one, and the raid still
    ///         opens with every one of them readied.
    /// </summary>
    [Test]
    public async Task PopulationIsSpreadOverTicks()
    {
        var gameTiming = Server.ResolveDependency<IGameTiming>();
        var spawnsOfTick = new Dictionary<GameTick, int>();
        var spawned = new List<EntityUid>();

        void OnEntityInitialized(Entity<MetaDataComponent> entity)
        {
            if (entity.Comp.EntityPrototype?.ID != _npcA.Id)
                return;

            spawnsOfTick[gameTiming.CurTick] = spawnsOfTick.GetValueOrDefault(gameTiming.CurTick) + 1;
            spawned.Add(entity.Owner);
        }

        SEntMan.EntityInitialized += OnEntityInitialized;
        try
        {
            var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _crowdedRule);
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            await Server.WaitAssertion(() =>
            {
                var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
                Assert.That(rule.RaidIndex, Is.EqualTo(0), "the first raid should have opened");
                var mapUid = rule.RaidMapUid!.Value;

                var maxPerTick = 0;
                foreach (var count in spawnsOfTick.Values)
                {
                    maxPerTick = Math.Max(maxPerTick, count);
                }

                TestContext.Out.WriteLine($"{spawned.Count} NPCs over {spawnsOfTick.Count} ticks, at most {maxPerTick} in one");

                // Enough to need several ticks, or the bound proves nothing.
                Assert.That(spawned.Count, Is.GreaterThan(KsRaidGenerationJob.PopulationSpawnsPerTick * 3),
                    "setup: the crowded theme should spawn many NPCs");
                Assert.That(maxPerTick, Is.LessThanOrEqualTo(KsRaidGenerationJob.PopulationSpawnsPerTick),
                    $"{maxPerTick} NPCs were spawned in one tick, past the population's budget of {KsRaidGenerationJob.PopulationSpawnsPerTick}");

                // Readied once the last is spawned: on the open map, none offers a ghost role.
                var onMap = 0;
                foreach (var npcUid in spawned)
                {
                    if (SEntMan.Deleted(npcUid) || SEntMan.GetComponent<TransformComponent>(npcUid).MapUid != mapUid)
                        continue;

                    onMap++;
                    Assert.That(SEntMan.HasComponent<GhostRoleComponent>(npcUid), Is.False, $"{SEntMan.ToPrettyString(npcUid)} still offers a ghost role");
                }

                Assert.That(onMap, Is.Positive, "no spawned NPC is on the raid map");

                Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
            });
        }
        finally
        {
            SEntMan.EntityInitialized -= OnEntityInitialized;
        }
    }

    /// <summary>
    ///     The first attempt throws as its NPC spawns: that attempt's map goes, and the raid opens on the next seed's.
    /// </summary>
    [Test]
    public async Task AnAttemptThatThrowsCostsOnlyThatAttempt()
    {
        // The failed attempt is logged as the error it is; that log is this test's subject, not a failure.
        await OverrideCVar(Side.Server, RTCVars.FailureLogLevel, LogLevel.Fatal);

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _flakyRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitAssertion(() =>
        {
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            Assert.That(rule.RaidIndex, Is.EqualTo(0), "the raid should open, not be skipped");

            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(rule.RaidMapUid!.Value);
            Assert.That(raidMap.Attempts, Is.EqualTo(2), "the raid should be the second attempt's map");

            var maps = 0;
            var query = SEntMan.AllEntityQueryEnumerator<KsRaidMapComponent>();
            while (query.MoveNext(out _))
            {
                maps++;
            }

            Assert.That(maps, Is.EqualTo(1), "the failed attempt's map should be deleted");

            Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
        });
    }

    /// <summary>
    ///     Rooms the corridors never reached stay on the facility's grid. As grids of their own they would have neither its
    ///         gravity, air and roof nor its tile lock, and keep the atlas's power.
    /// </summary>
    [Test]
    public async Task RoomsCutOffStayOnTheFacilitysGrid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _scatteredRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitAssertion(() =>
        {
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var mapUid = rule.RaidMapUid!.Value;

            var gridUids = new List<EntityUid>();
            var query = SEntMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
            while (query.MoveNext(out var gridUid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == mapUid)
                    gridUids.Add(gridUid);
            }

            var facilityUid = SEntMan.GetComponent<KsRaidMapComponent>(mapUid).GridUid;
            Assert.That(gridUids, Is.EqualTo(new[] { facilityUid }), "a room nothing leads to split off from the facility");
            Assert.That(CountTileIslands(facilityUid), Is.GreaterThan(1), "the test needs a room that nothing leads to");

            Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
        });
    }

    /// <summary>
    ///     How many groups of touching tiles a grid has.
    /// </summary>
    private int CountTileIslands(EntityUid gridUid)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var tiles = new HashSet<Vector2i>();
        foreach (var tileRef in mapSystem.GetAllTiles(gridUid, SEntMan.GetComponent<MapGridComponent>(gridUid)))
        {
            tiles.Add(tileRef.GridIndices);
        }

        var islands = 0;
        var frontier = new Stack<Vector2i>();
        while (tiles.Count > 0)
        {
            islands++;
            var start = tiles.First();
            tiles.Remove(start);
            frontier.Push(start);

            while (frontier.TryPop(out var tile))
            {
                foreach (var offset in new Vector2i[] { (0, 1), (0, -1), (1, 0), (-1, 0) })
                {
                    if (tiles.Remove(tile + offset))
                        frontier.Push(tile + offset);
                }
            }
        }

        return islands;
    }
}
