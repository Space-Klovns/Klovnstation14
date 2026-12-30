#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Population;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A zone's strays (<see cref="KsRaidZoneStrays"/>; mechanism tests on a sectored test theme where every outer
///         room of the strays' kind draws some): they are in every sector of their kind and nowhere off the outer
///         ring, the zone's own NPCs keep apart from them, rooms near a turret take none, they are kept up as a group
///         of their own, and arrivals land away from the group's living members. Every number is read from the theme.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPopulationSystem))]
public sealed class KsRaidStraysTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleStrays";
    private readonly EntProtoId _turretRule = "KsTestExtractionRuleStraysTurrets";
    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeStrays";
    private readonly ProtoId<KsRaidThemePrototype> _turretTheme = "KsTestRaidThemeStraysTurrets";
    private readonly EntProtoId _garrison = "KsTestRaidStrayGarrison";
    private readonly EntProtoId _stray = "KsTestRaidStray";
    private readonly EntProtoId _turret = "KsTestRaidStrayTurret";

    private const float GenerationCapSeconds = 120f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRaidStrayGarrison
  components:
  - type: MobState

- type: entity
  id: KsTestRaidStray
  components:
  - type: MobState

# The first outer kind has strays, the second none; the belt and the core claim strays too, which only the outer ring
# may have.
- type: ksRaidTheme
  id: KsTestRaidThemeStrays
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 3
  maxNpcs: 400
  zones:
  - ring: Outer
    minSectors: 1
    maxSectors: 2
    npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidStrayGarrison
    reinforcement:
      openingFraction: 1
      interval: 3
      stopBeforeEnd: 120
    strays:
      roomChance: 1
      npcBudgetPerRoom: 1
      separation: 2
      npcs:
      - entity: KsTestRaidStray
      reinforcement:
        openingFraction: 1
        interval: 3
        groupSize: 1
        stopBeforeEnd: 120
        clearance: 0
        sightRange: 0
        retryDelay: 1
        tilesTried: 1000
  - ring: Outer
    minSectors: 1
    npcBudgetPerRoom: 2
    npcs:
    - entity: KsTestRaidStrayGarrison
  - ring: Belt
    strays:
      roomChance: 1
      npcs:
      - entity: KsTestRaidStray
  - ring: Core
    strays:
      roomChance: 1
      npcs:
      - entity: KsTestRaidStray

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleStrays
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
      - KsTestRaidThemeStrays

- type: entity
  parent: KsRaidTurretLaser
  id: KsTestRaidStrayTurret

- type: entity
  parent: KsRaidTurretConsole
  id: KsTestRaidStrayTurretConsole

- type: entity
  id: KsTestRaidStraySign
  components:
  - type: WallMount
  - type: Transform

# Every outer sector has turrets and strays kept off them.
- type: ksRaidTheme
  id: KsTestRaidThemeStraysTurrets
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 0
  maxNpcs: 400
  turretControl:
    console: KsTestRaidStrayTurretConsole
    warningSign: KsTestRaidStraySign
    directionSign: KsTestRaidStraySign
    roomSign: KsTestRaidStraySign
  zones:
  - ring: Outer
    turrets:
      turret: KsTestRaidStrayTurret
      minPerGroup: 4
      maxPerGroup: 4
      minSpacing: 4
      clearance: 6
    strays:
      roomChance: 1
      turretClearance: 3
      npcs:
      - entity: KsTestRaidStray
  - ring: Belt
  - ring: Core

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleStraysTurrets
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
      - KsTestRaidThemeStraysTurrets
";

    private sealed record Placed(EntityUid Uid, Vector2i Tile, KsRaidRoom? Room);

    private KsRaidZoneStrays OuterStrays(ProtoId<KsRaidThemePrototype> theme) =>
        SProtoMan.Index(theme).Zones.First(zone => zone.Ring == KsRaidRing.Outer && zone.Strays != null).Strays!;

    private async Task<EntityUid> StartRaid(EntProtoId ruleId)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        return SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
    }

    /// <summary>
    ///     The living entities of <paramref name="prototype"/> on the map, with their tile and the room it is in.
    /// </summary>
    private List<Placed> LiveOn(EntityUid mapUid, EntProtoId prototype)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var mapSystem = Server.System<SharedMapSystem>();
        var roomOfTile = new Dictionary<Vector2i, KsRaidRoom>();
        foreach (var room in raidMap.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                roomOfTile[tile] = room;
            }
        }

        var found = new List<Placed>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid
                || metaDataComponent.EntityPrototype?.ID != prototype.Id
                || SEntMan.IsQueuedForDeletion(uid)
                || SEntMan.TryGetComponent<MobStateComponent>(uid, out var mobStateComponent) && mobStateComponent.CurrentState == MobState.Dead)
                continue;

            var tile = mapSystem.TileIndicesFor(raidMap.GridUid, gridComponent, transformComponent.Coordinates);
            found.Add(new Placed(uid, tile, roomOfTile.GetValueOrDefault(tile)));
        }

        return found;
    }

    private static int Chebyshev(Vector2i first, Vector2i second) => Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));

    private void Kill(IEnumerable<EntityUid> uids)
    {
        var mobStateSystem = Server.System<MobStateSystem>();
        foreach (var uid in uids.ToList())
        {
            mobStateSystem.ChangeMobState(uid, MobState.Dead);
        }
    }

    /// <summary>
    ///     No stray stands near an insertion, or near an NPC of its zone's garrison.
    /// </summary>
    private void AssertStraysKeepApart(EntityUid mapUid)
    {
        var theme = SProtoMan.Index(_theme);
        var separation = OuterStrays(_theme).Separation;
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var walked = KsRaidTestHelpers.WalkOver(raidMap, raidMap.InsertionTiles);
        var strays = LiveOn(mapUid, _stray);
        var garrison = LiveOn(mapUid, _garrison)
            .Where(npc => npc.Room is { } room && theme.Zones[room.Zone].Strays != null)
            .ToList();

        Assert.That(strays, Is.Not.Empty, "no stray stands, so nothing was checked");
        Assert.That(garrison, Is.Not.Empty, "nobody of the strays' zone stands, so nothing was checked");

        foreach (var stray in strays)
        {
            Assert.That(walked.TryGetValue(stray.Tile, out var steps), Is.True, $"the stray at {stray.Tile} cannot be walked to");
            Assert.That(steps, Is.GreaterThan(theme.NpcSafeDistance), $"the stray at {stray.Tile} is {steps} steps from an insertion");

            foreach (var npc in garrison)
            {
                Assert.That(Chebyshev(stray.Tile, npc.Tile), Is.GreaterThan(separation),
                    $"the zone's NPC at {npc.Tile} stands within {separation} of the stray at {stray.Tile}");
            }
        }
    }

    /// <summary>
    ///     At the opening, strays stand in every sector of the kind that has them and in no other, away from the insertions
    ///         and from their zone's garrison.
    /// </summary>
    [Test]
    public async Task StraysInEverySectorOfTheirKindKeepingApart()
    {
        var mapUid = await StartRaid(_rule);

        await Server.WaitAssertion(() =>
        {
            var theme = SProtoMan.Index(_theme);
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var strays = LiveOn(mapUid, _stray);
            var straySectors = new HashSet<int>();
            foreach (var stray in strays)
            {
                Assert.That(stray.Room, Is.Not.Null, $"a stray stands at {stray.Tile}, in no room");
                Assert.That(stray.Room!.Ring, Is.EqualTo(KsRaidRing.Outer), $"a stray stands in the {stray.Room.Ring} at {stray.Tile}");
                straySectors.Add(stray.Room.Sector);
            }

            var sectorsWithStrays = 0;
            foreach (var room in raidMap.Rooms.Where(room => room.Ring == KsRaidRing.Outer && room.Sector >= 0 && room.Role != KsRaidRoomRole.Gate))
            {
                if (theme.Zones[room.Zone].Strays == null)
                {
                    Assert.That(straySectors, Does.Not.Contain(room.Sector), $"sector {room.Sector}, of a kind without strays, has some");
                    continue;
                }

                sectorsWithStrays++;
                Assert.That(straySectors, Does.Contain(room.Sector), $"sector {room.Sector}, of a kind with strays, has none");
            }

            Assert.That(sectorsWithStrays, Is.Positive, "no sector is of the kind with strays, so nothing was checked");
        });
        await Server.WaitAssertion(() => AssertStraysKeepApart(mapUid));
    }

    [Test]
    public async Task NoStraysNearTurrets()
    {
        var mapUid = await StartRaid(_turretRule);

        await Server.WaitAssertion(() =>
        {
            var clearance = OuterStrays(_turretTheme).TurretClearance;
            var turrets = LiveOn(mapUid, _turret);
            var strays = LiveOn(mapUid, _stray);

            Assert.That(turrets, Is.Not.Empty, "no turret was placed, so nothing was checked");
            Assert.That(strays, Is.Not.Empty, "no stray stands, so nothing was checked");

            foreach (var stray in strays)
            {
                foreach (var turret in turrets)
                {
                    var nearest = stray.Room!.Tiles.Min(tile => Chebyshev(tile, turret.Tile));
                    Assert.That(nearest, Is.GreaterThan(clearance),
                        $"the stray at {stray.Tile} is in a room {nearest} tiles from the turret at {turret.Tile}");
                }
            }
        });
    }

    [Test]
    public async Task StrayGroupsAreTheirOwn()
    {
        var mapUid = await StartRaid(_rule);
        var garrisonCounts = new Dictionary<KsRaidReinforcementGroupKey, int>();
        var known = new HashSet<EntityUid>();

        await Server.WaitPost(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            Assert.That(state.Groups.Values.Any(group => group.Strays), Is.True, "no stray group was made");
            Assert.That(state.Groups.Values.Any(group => !group.Strays), Is.True, "no garrison group was made");
            foreach (var group in state.Groups.Values.Where(group => !group.Strays))
            {
                garrisonCounts[group.Key] = group.Members.Count;
            }

            Kill(LiveOn(mapUid, _stray).Select(stray => stray.Uid));
            known.UnionWith(LiveOn(mapUid, _garrison).Select(npc => npc.Uid));
        });

        var interval = OuterStrays(_theme).Reinforcement!.Interval.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, (float) (interval * 4)));

        await Server.WaitAssertion(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            var arrived = LiveOn(mapUid, _stray);
            Assert.That(arrived, Is.Not.Empty, "no stray arrived in four intervals");
            Assert.That(LiveOn(mapUid, _garrison).Select(npc => npc.Uid), Is.SubsetOf(known), "the garrison was topped up by the strays' deaths");

            foreach (var stray in arrived)
            {
                var memberComponent = SComp<KsRaidGroupMemberComponent>(stray.Uid);
                Assert.That(state.Groups[memberComponent.Group].Strays, Is.True, $"a stray arrived into garrison group {memberComponent.Group}");
            }

            foreach (var group in state.Groups.Values)
            {
                Assert.That(group.Members, Has.Count.LessThanOrEqualTo(group.Target), $"group {group.Key} is past its plan");
                if (!group.Strays)
                    Assert.That(group.Members, Has.Count.EqualTo(garrisonCounts[group.Key]), $"garrison group {group.Key} changed");
            }
        });
    }

    [Test]
    public async Task ArrivalsScatter()
    {
        var mapUid = await StartRaid(_rule);
        KsRaidReinforcementGroup group = default!;
        HashSet<KsRaidRoom> farthestRooms = default!;
        EntityUid kept = default;

        await Server.WaitPost(() =>
        {
            var state = SComp<KsRaidReinforcementStateComponent>(mapUid);
            group = state.Groups.Values.Where(group => group.Strays).MaxBy(group => group.Members.Count)!;
            Assert.That(group.Members, Has.Count.GreaterThan(2), "no stray group has members in several rooms");

            // One member is kept; the rest die, so the group is below its plan with everyone in one room.
            kept = group.Members.First();
            Kill(group.Members.Where(uid => uid != kept));
            farthestRooms = FarthestAvailableRooms(mapUid, group, kept);
        });

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (OuterStrays(_theme).Reinforcement!.Interval.TotalSeconds * 4));
        for (var tick = 0; tick < capTicks && group.Members.Count < 2; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(group.Members, Has.Count.EqualTo(2), "nobody arrived in four intervals");
            var arrival = LiveOn(mapUid, _stray).Single(stray => group.Members.Contains(stray.Uid) && stray.Uid != kept);
            Assert.That(farthestRooms, Does.Contain(arrival.Room),
                $"the arrival at {arrival.Tile} is not in the room farthest from the live member");
        });
    }

    /// <summary>
    ///     The rooms of <paramref name="group"/> an arrival could stand in whose centre is farthest from
    ///         <paramref name="memberUid"/>'s position (ties all kept).
    /// </summary>
    private HashSet<KsRaidRoom> FarthestAvailableRooms(EntityUid mapUid, KsRaidReinforcementGroup group, EntityUid memberUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var theme = SProtoMan.Index(_theme);
        var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
        var transformSystem = Server.System<SharedTransformSystem>();
        var turfSystem = Server.System<TurfSystem>();
        var keptClear = Server.System<KsRaidPopulationSystem>().GetKeptClearTiles((mapUid, raidMap));
        var memberPosition = Vector2.Transform(transformSystem.GetWorldPosition(memberUid), transformSystem.GetInvWorldMatrix(raidMap.GridUid));

        var scores = new Dictionary<KsRaidRoom, float>();
        foreach (var room in group.Rooms)
        {
            var available = room.Tiles.Any(tile =>
                raidMap.Distance.TryGetValue(tile, out var steps)
                && steps > theme.NpcSafeDistance
                && !keptClear.Contains(tile)
                && !turfSystem.IsTileBlocked(raidMap.GridUid, tile, CollisionGroup.MobMask, grid: gridComponent));

            if (available)
                scores[room] = Vector2.Distance(room.Bounds.Center, memberPosition);
        }

        var best = scores.Values.Max();
        return scores.Where(pair => pair.Value >= best - 0.001f).Select(pair => pair.Key).ToHashSet();
    }
}
