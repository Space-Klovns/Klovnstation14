#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A raid's scavengers arrive over time (mechanism tests, on a sectored test theme whose outer zone is topped up
///         every few seconds): the opening stands only part of the plan; arrivals are out of the contractors' sight and
///         clear of them; kills are replaced, never past the plan or the theme's cap; nothing arrives before it is
///         due, nor near the purge. Every number is read from the test theme.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidReinforcementSystem))]
public sealed class KsRaidReinforcementTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleReinforced";
    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeReinforced";
    private readonly EntProtoId _npc = "KsTestRaidReinforcementNpc";
    private readonly EntProtoId _contractor = "KsTestRaidReinforcementContractor";
    private readonly EntProtoId _ghost = "KsTestRaidReinforcementGhost";
    private readonly EntProtoId _farRule = "KsTestExtractionRuleReinforcedFar";

    private const float GenerationCapSeconds = 120f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRaidReinforcementNpc
  components:
  - type: MobState

- type: entity
  id: KsTestRaidReinforcementContractor
  components:
  - type: MobState

# A ghost: no mob state.
- type: entity
  id: KsTestRaidReinforcementGhost

# Every outer sector is the one kind, so every sector is a group.
- type: ksRaidTheme
  id: KsTestRaidThemeReinforced
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 0
  maxNpcs: 40
  zones:
  - ring: Outer
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidReinforcementNpc
    reinforcement:
      openingFraction: 0.3
      interval: 6
      groupSize: 2
      stopBeforeEnd: 120
      clearance: 6
      sightRange: 20
      retryDelay: 1
      tilesTried: 60
  - ring: Belt
  - ring: Core

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleReinforced
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeReinforced

# The same, with a clearance no tile satisfies: no arrival can come while a contractor counts.
- type: ksRaidTheme
  id: KsTestRaidThemeReinforcedFar
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 0
  maxNpcs: 40
  zones:
  - ring: Outer
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidReinforcementNpc
    reinforcement:
      openingFraction: 0.3
      interval: 6
      groupSize: 2
      stopBeforeEnd: 120
      clearance: 1000
      sightRange: 20
      retryDelay: 1
      tilesTried: 60
  - ring: Belt
  - ring: Core

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleReinforcedFar
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeReinforcedFar
";

    private KsRaidThemePrototype Theme => SProtoMan.Index(_theme);

    private KsRaidZoneReinforcement Settings => Theme.Zones.First(zone => zone.Reinforcement != null).Reinforcement!;

    private async Task<(EntityUid RuleUid, EntityUid MapUid)> StartRaid(EntProtoId? ruleId = null)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId ?? _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        return (ruleUid, SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value);
    }

    private async Task RunSeconds(double seconds)
    {
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, (float) seconds));
    }

    private List<EntityUid> LiveNpcsOn(EntityUid mapUid)
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent, out var mobStateComponent))
        {
            if (transformComponent.MapUid == mapUid
                && metaDataComponent.EntityPrototype?.ID == _npc.Id
                && mobStateComponent.CurrentState != MobState.Dead
                && !SEntMan.IsQueuedForDeletion(uid))
                found.Add(uid);
        }

        return found;
    }

    /// <summary>
    ///     The living mobs on the raid map that are not the test's NPCs: whatever a room template brought.
    /// </summary>
    private int LiveOtherMobsOn(EntityUid mapUid)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent, out var mobStateComponent))
        {
            if (transformComponent.MapUid == mapUid
                && metaDataComponent.EntityPrototype?.ID != _npc.Id
                && mobStateComponent.CurrentState != MobState.Dead
                && !SEntMan.IsQueuedForDeletion(uid))
                count++;
        }

        return count;
    }

    private static int Planned(KsRaidReinforcementStateComponent state) => state.Groups.Values.Sum(group => group.Target);

    private static int Standing(KsRaidReinforcementStateComponent state) => state.Groups.Values.Sum(group => group.Members.Count);

    private void Kill(IEnumerable<EntityUid> uids)
    {
        var mobStateSystem = Server.System<MobStateSystem>();
        foreach (var uid in uids.ToList())
        {
            mobStateSystem.ChangeMobState(uid, MobState.Dead);
        }
    }

    [Test]
    public async Task OpeningPlacesOnlyAShare()
    {
        var (_, mapUid) = await StartRaid();

        await Server.WaitAssertion(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            var standing = LiveNpcsOn(mapUid);

            Assert.That(state.Groups, Is.Not.Empty, "the reinforced zone made no group");
            Assert.That(Standing(state), Is.LessThan(Planned(state)), "the whole plan stands at the opening: nothing is left to arrive");
            Assert.That(Standing(state), Is.GreaterThan(0), "nothing stands at the opening");
            Assert.That(standing, Has.Count.EqualTo(Standing(state)), "an NPC stands that no group counts, or the other way round");
            foreach (var uid in standing)
            {
                Assert.That(SEntMan.HasComponent<KsRaidGroupMemberComponent>(uid), Is.True, $"{SEntMan.ToPrettyString(uid)} is not marked as a group member");
            }
        });
    }

    [Test]
    public async Task ArrivalsAreUnseenAndAway()
    {
        var (_, mapUid) = await StartRaid();
        var settings = Settings;
        EntityUid contractorUid = default;
        var known = new HashSet<EntityUid>();

        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            var tile = state.Groups.Values.First().Rooms[0].Tiles[0];
            var coordinates = Server.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
            contractorUid = SEntMan.SpawnEntity(_contractor, coordinates);
            var deployed = new KsRaidDeployedEvent(SComp<KsRaidMapComponent>(mapUid).RuleUid, contractorUid, mapUid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref deployed);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, contractorUid);
            known.UnionWith(LiveNpcsOn(mapUid));
        });

        var arrivals = 0;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (settings.Interval.TotalSeconds * 4));
        for (var tick = 0; tick < capTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var transformSystem = Server.System<SharedTransformSystem>();
                var examineSystem = Server.System<ExamineSystemShared>();
                var contractorPosition = transformSystem.GetWorldPosition(contractorUid);
                foreach (var uid in LiveNpcsOn(mapUid))
                {
                    if (!known.Add(uid))
                        continue;

                    arrivals++;
                    var distance = (transformSystem.GetWorldPosition(uid) - contractorPosition).Length();
                    Assert.That(distance, Is.GreaterThanOrEqualTo(settings.Clearance), $"{SEntMan.ToPrettyString(uid)} arrived {distance} from the contractor");
                    Assert.That(examineSystem.InRangeUnOccluded(contractorUid, transformSystem.GetMapCoordinates(uid), settings.SightRange), Is.False,
                        $"{SEntMan.ToPrettyString(uid)} arrived in the contractor's sight");
                }
            });
        }

        Assert.That(arrivals, Is.Positive, "nobody arrived in four intervals, so nothing was checked");
    }

    /// <summary>
    ///     Groups with their own sight range share one pass's sight cache but not each other's answers: a tile out of
    ///         sight of a short-sighted group's range is in view of a far-sighted group's, and the cache says so for both.
    /// </summary>
    [Test]
    public async Task SightCacheKeepsAnswersPerSightRange()
    {
        var (_, mapUid) = await StartRaid();
        var nearRange = 0.5f;
        var farRange = Settings.SightRange;

        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
            var tiles = SComp<KsRaidReinforcementStateComponent>(mapUid).Groups.Values.SelectMany(group => group.Rooms).SelectMany(room => room.Tiles).ToList();
            var mapSystem = Server.System<SharedMapSystem>();
            var transformSystem = Server.System<SharedTransformSystem>();
            var contractorUid = SEntMan.SpawnEntity(_contractor, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tiles[0]));
            var watchers = new List<(EntityUid Uid, System.Numerics.Vector2 Position)>();
            var sightSystem = Server.System<KsRaidSightSystem>();

            // A tile walled in on every side, like a freezer behind its airlock, sees no other tile at any range, so the
            //      contractor moves on until some tile is out of its sight at the near range and in it at the far one.
            Vector2i? probe = null;
            foreach (var watchTile in tiles)
            {
                var coordinates = mapSystem.GridTileToLocal(grid.Owner, grid.Comp, watchTile);
                transformSystem.SetCoordinates(contractorUid, coordinates);
                watchers.Clear();
                watchers.Add((contractorUid, coordinates.Position));

                foreach (var tile in tiles)
                {
                    if (!sightSystem.IsSeen(grid, tile, watchers, nearRange) && sightSystem.IsSeen(grid, tile, watchers, farRange))
                    {
                        probe = tile;
                        break;
                    }
                }

                if (probe != null)
                    break;
            }

            Assert.That(probe, Is.Not.Null, "no tile is out of sight at the near range and in sight at the far one, so nothing was checked");

            var cache = new KsRaidSightCache();
            Assert.That(sightSystem.IsSeen(grid, probe!.Value, watchers, nearRange, cache), Is.False);
            Assert.That(sightSystem.IsSeen(grid, probe.Value, watchers, farRange, cache), Is.True, "the far range was answered with the near range's cached answer");
        });
    }

    /// <summary>
    ///     Arrivals judge sight and clearance by the contractors who are mobs with a player in them. On a theme whose
    ///         clearance no tile satisfies, a living controlled contractor stops every arrival, and a ghost that used
    ///         the pad stops none.
    /// </summary>
    [Test]
    public async Task OnlyALivingControlledContractorKeepsArrivalsAway([Values] bool living)
    {
        var (_, mapUid) = await StartRaid(_farRule);
        var interval = Settings.Interval.TotalSeconds;
        var known = new HashSet<EntityUid>();
        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var tile = SComp<KsRaidReinforcementStateComponent>(mapUid).Groups.Values.First().Rooms[0].Tiles[0];
            var coordinates = Server.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
            var contractorUid = SEntMan.SpawnEntity(living ? _contractor : _ghost, coordinates);
            var deployed = new KsRaidDeployedEvent(raidMap.RuleUid, contractorUid, mapUid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref deployed);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, contractorUid);
            known.UnionWith(LiveNpcsOn(mapUid));
        });

        var arrivals = 0;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (interval * 4));
        for (var tick = 0; tick < capTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => arrivals += LiveNpcsOn(mapUid).Count(uid => known.Add(uid)));
        }

        if (living)
            Assert.That(arrivals, Is.Zero, "someone arrived within the clearance of a living contractor");
        else
            Assert.That(arrivals, Is.Positive, "a ghost kept the arrivals away");
    }

    /// <summary>
    ///     Arrivals keep off the tiles the opening population keeps clear: half the tiles of every group's rooms are
    ///         reserved by the hazards, and nobody arrives on one.
    /// </summary>
    [Test]
    public async Task ArrivalsKeepOffReservedTiles()
    {
        var (_, mapUid) = await StartRaid();
        var settings = Settings;
        var known = new HashSet<EntityUid>();
        var reserved = new HashSet<Vector2i>();

        await Server.WaitPost(() =>
        {
            var hazardComponent = SEntMan.EnsureComponent<KsRaidHazardComponent>(mapUid);
            foreach (var group in SComp<KsRaidReinforcementStateComponent>(mapUid).Groups.Values)
            {
                foreach (var room in group.Rooms)
                {
                    foreach (var tile in room.Tiles)
                    {
                        if ((tile.X + tile.Y) % 2 == 0)
                            reserved.Add(tile);
                    }
                }
            }

            // The hazard systems alone write what they keep clear; the set is reached by reflection, as a test standing
            // in for a hazard has no other way to add to it.
            var reservedTiles = (HashSet<Vector2i>) typeof(KsRaidHazardComponent).GetField(nameof(KsRaidHazardComponent.ReservedTiles))!.GetValue(hazardComponent)!;
            reservedTiles.UnionWith(reserved);
            known.UnionWith(LiveNpcsOn(mapUid));
        });

        var arrivals = 0;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (settings.Interval.TotalSeconds * 4));
        for (var tick = 0; tick < capTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
                var mapSystem = Server.System<SharedMapSystem>();
                foreach (var uid in LiveNpcsOn(mapUid))
                {
                    if (!known.Add(uid))
                        continue;

                    arrivals++;
                    var tile = mapSystem.TileIndicesFor(raidMap.GridUid, gridComponent, SComp<TransformComponent>(uid).Coordinates);
                    Assert.That(reserved, Does.Not.Contain(tile), $"{SEntMan.ToPrettyString(uid)} arrived on the reserved tile {tile}");
                }
            });
        }

        Assert.That(arrivals, Is.Positive, "nobody arrived in four intervals, so nothing was checked");
    }

    [Test]
    public async Task KillsAreReplacedButNeverPastThePlan()
    {
        var (_, mapUid) = await StartRaid();
        var settings = Settings;
        var maxNpcs = Theme.MaxNpcs;

        // Each group is left short by a number a whole arrival does not fit, where it can be: an arrival that ignored the
        // plan would go past it.
        await Server.WaitPost(() =>
        {
            foreach (var group in SComp<KsRaidReinforcementStateComponent>(mapUid).Groups.Values)
            {
                var members = group.Members.ToList();
                var keep = 0;
                while (keep < members.Count && settings.GroupSize > 1 && (group.Target - keep) % settings.GroupSize == 0)
                {
                    keep++;
                }

                Kill(members.Skip(keep));
            }
        });

        var planned = 0;
        await Server.WaitPost(() => planned = Planned(SComp<KsRaidReinforcementStateComponent>(mapUid)));

        // Each arrival brings at most a group; every group gets one each interval, and a try can fail once.
        var capSeconds = (planned / settings.GroupSize + 3) * (settings.Interval.TotalSeconds + settings.RetryDelay.TotalSeconds) * 2;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) capSeconds);
        var recovered = false;
        for (var tick = 0; tick < capTicks && !recovered; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
                foreach (var group in state.Groups.Values)
                {
                    Assert.That(group.Members.Count, Is.LessThanOrEqualTo(group.Target), "a group went past its plan");
                }

                // The cap counts every living mob on the map, whoever put it there: a room's monkey takes a place too.
                var others = LiveOtherMobsOn(mapUid);
                var live = LiveNpcsOn(mapUid).Count;
                Assert.That(live + others, Is.LessThanOrEqualTo(maxNpcs), "the raid went past the theme's NPC cap");
                // Counted from the map too: a death the groups never heard of would leave them full from the start.
                var expected = System.Math.Min(planned, maxNpcs - others);
                recovered = Standing(state) == expected && live == expected && expected > 0;
            });
        }

        Assert.That(recovered, Is.True, $"the population did not return to its plan of {planned}, less what else lives on the map, within {capSeconds} s");
    }

    [Test]
    public async Task NothingArrivesBeforeTheInterval()
    {
        var (_, mapUid) = await StartRaid();
        var settings = Settings;
        var before = 0;
        await Server.WaitPost(() =>
        {
            Kill(LiveNpcsOn(mapUid).Take(1));
            before = LiveNpcsOn(mapUid).Count;
        });

        await RunSeconds(settings.Interval.TotalSeconds / 3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Standing(SComp<KsRaidReinforcementStateComponent>(mapUid)), Is.LessThan(Planned(SComp<KsRaidReinforcementStateComponent>(mapUid))), "precondition: a group is below its plan");
            Assert.That(LiveNpcsOn(mapUid), Has.Count.EqualTo(before), "somebody arrived before the interval had passed");
        });
    }

    [Test]
    public async Task NothingArrivesNearThePurge()
    {
        var (ruleUid, mapUid) = await StartRaid();
        var settings = Settings;
        var before = 0;
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), settings.StopBeforeEnd / 2), Is.True);
            Kill(LiveNpcsOn(mapUid));
            before = LiveNpcsOn(mapUid).Count;
        });

        await RunSeconds(settings.Interval.TotalSeconds * 3);

        await Server.WaitAssertion(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            Assert.That(Standing(state), Is.LessThan(Planned(state)), "precondition: the groups are below their plans");
            Assert.That(LiveNpcsOn(mapUid), Has.Count.EqualTo(before), "somebody arrived inside the stop time");
        });
    }
}
