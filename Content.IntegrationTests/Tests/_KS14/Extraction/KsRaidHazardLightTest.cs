#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Security;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Light.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using PointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The hazard lights a theme hangs at its hazards (<c>hazardLight</c> on the hot rooms, breaches, gates, turret
///         control and plant). Mechanism, on test lights standing in for the stock one, one prototype per anchor kind so each
///         is counted on its own: each stands against a wall within <see cref="KsRaidHazardLightSystem.JambReach"/>
///         of its door or site, is a bus load, and goes dark with the plant. Content: the stock yellow hazard light, given
///         through data as it is, shines when the plant is on and is dark when it is off.
/// </summary>
[TestFixture]
public sealed class KsRaidHazardLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestHazardLightBase
  components:
  - type: Transform
  - type: PointLight
    enabled: false
  - type: ApcPowerReceiver
  - type: LitOnPowered

- type: entity
  parent: KsTestHazardLightBase
  id: KsTestHazardLightHot

- type: entity
  parent: KsTestHazardLightBase
  id: KsTestHazardLightBreach

- type: entity
  parent: KsTestHazardLightBase
  id: KsTestHazardLightGate

- type: entity
  parent: KsTestHazardLightBase
  id: KsTestHazardLightCheckpoint

- type: entity
  id: KsTestHazardLightEdge
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Void

- type: entity
  id: KsTestHazardLightLootItem

- type: entityTable
  id: KsTestHazardLightLootTable
  table: !type:AllSelector
    children:
    - id: KsTestHazardLightLootItem

- type: ksRaidTheme
  id: KsTestRaidThemeHazardLit
  dungeon: KsTestRaidConfigPowered
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestBusGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
    hazardLight: PoweredLightHazardYellow
  zones:
  - maxDistanceFraction: 0.5
    hotRooms:
      source: KsRaidHotSource
      loot: KsTestHazardLightLootTable
      minPerGroup: 2
      maxPerGroup: 3
      minFreeTiles: 1
      hazardLight: KsTestHazardLightHot
    breaches:
      minPerGroup: 2
      maxPerGroup: 3
      minDetour: 1
      edgeMarker: KsTestHazardLightEdge
      hazardLight: KsTestHazardLightBreach
  - powered: true
    hotRooms:
      source: KsRaidHotSource
      loot: KsTestHazardLightLootTable
      minPerGroup: 2
      maxPerGroup: 3
      minFreeTiles: 1
      hazardLight: KsTestHazardLightHot
    breaches:
      minPerGroup: 2
      maxPerGroup: 3
      minDetour: 1
      edgeMarker: KsTestHazardLightEdge
      hazardLight: KsTestHazardLightBreach
  - powered: true
    hotRooms:
      source: KsRaidHotSource
      loot: KsTestHazardLightLootTable
      minPerGroup: 2
      maxPerGroup: 3
      minFreeTiles: 1
      hazardLight: KsTestHazardLightHot
    breaches:
      minPerGroup: 2
      maxPerGroup: 3
      minDetour: 1
      edgeMarker: KsTestHazardLightEdge
      hazardLight: KsTestHazardLightBreach

- type: ksRaidTheme
  id: KsTestRaidThemeHazardGates
  dungeon: KsTestDungeonSectored
  requireCore: true
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 2
  minReachableRooms: 3
  zones:
  - ring: Outer
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      rows: { min: 2, max: 2 }
      doorways: { min: 2, max: 2 }
      hazardLight: KsTestHazardLightGate
  - ring: Belt
    passageSecurity:
      gate: KsTeslaGateBusFed
      chance: 0
      minSpacing: 0
      safeDistance: 0
      checkpointChance: 1
      hazardLight: KsTestHazardLightCheckpoint
      hazardLightBothSides: true
  - ring: Core

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleHazardLit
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
      - KsTestRaidThemeHazardLit
";

    private readonly EntProtoId _rule = "KsTestExtractionRuleHazardLit";
    private readonly ProtoId<KsRaidThemePrototype> _gatesTheme = "KsTestRaidThemeHazardGates";
    private readonly EntProtoId _hotLight = "KsTestHazardLightHot";
    private readonly EntProtoId _breachLight = "KsTestHazardLightBreach";
    private readonly EntProtoId _gateLight = "KsTestHazardLightGate";
    private readonly EntProtoId _checkpointLight = "KsTestHazardLightCheckpoint";
    private readonly EntProtoId _stockLight = "PoweredLightHazardYellow";

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;
    private const int MaxTicksPerDungeon = 20000;
    private static readonly int[] GateSeeds = [1, 2, 3];
    private const int HazardSeed = 1;

    /// <summary>
    ///     How far, in tiles on either axis, from a checkpoint's first tile its lights are looked for.
    /// </summary>
    private const int CheckpointReach = 4;

    private List<(EntityUid Uid, Vector2i Tile)> GetLights(EntityUid mapUid, EntProtoId prototype)
    {
        var gridUid = GetGridUid(mapUid);
        var grid = SComp<MapGridComponent>(gridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var lights = new List<(EntityUid, Vector2i)>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && metaDataComponent.EntityPrototype?.ID == prototype.Id)
                lights.Add((uid, mapSystem.TileIndicesFor(gridUid, grid, transformComponent.Coordinates)));
        }

        return lights;
    }

    /// <summary>
    ///     The grid of a raid map: the map itself on a laid-out dungeon, which makes its grid the map.
    /// </summary>
    private EntityUid GetGridUid(EntityUid mapUid)
    {
        var gridUid = SComp<KsRaidMapComponent>(mapUid).GridUid;
        return gridUid == default ? mapUid : gridUid;
    }

    private static int Reach(Vector2i first, Vector2i second)
    {
        return Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));
    }

    private bool IsOn(EntityUid uid)
    {
        return SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiverComponent)
            && (!receiverComponent.NeedsPower || receiverComponent.NetworkLoad.ReceivingPower > 0f)
            && SComp<PointLightComponent>(uid).Enabled;
    }

    private void AssertAgainstWall(EntityUid mapUid, IEnumerable<(EntityUid Uid, Vector2i Tile)> lights, string label)
    {
        var gridUid = GetGridUid(mapUid);
        var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles((gridUid, SComp<MapGridComponent>(gridUid)));
        foreach (var (uid, tile) in lights)
        {
            Assert.That(SEntMan.HasComponent<KsPowerBusLoadComponent>(uid), Is.True, $"{label} at {tile} should be a bus load");
            Assert.That(
                KsRaidTileSystem.TryGetWallSide(tiles, tile, out _, KsRaidTileFlags.Wall),
                Is.True,
                $"{label} at {tile} should hang against a wall");
        }
    }

    /// <summary>
    ///     A generated powered raid: the plant's lights stand at the jambs of its room's doors and the hot-room and
    ///         breach lights at a door's jamb, each against a wall and on the bus; the stock hazard light is lit with
    ///         the plant on and dark with it off; the test lights likewise.
    /// </summary>
    [Test]
    public async Task TestLightsStandAtTheirHazardsAndGoOutWithThePlant()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        // A fixed seed: the theme breaches a room only for some seeds, and the test needs one that does.
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, KsRaidTestHelpers.GetRuleThemes(Pair, _rule).Select(theme => (theme, HazardSeed)).ToList());
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await Pair.RunTicksSync(SettleTicks);

        var lit = new List<EntityUid>();
        var stock = new List<EntityUid>();
        await Server.WaitAssertion(() =>
        {
            var raidPower = SComp<KsRaidPowerComponent>(raidMapUid);
            var hazard = SComp<KsRaidHazardComponent>(raidMapUid);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var grid = SComp<MapGridComponent>(raidMap.GridUid);

            var plantLights = GetLights(raidMapUid, _stockLight);
            Assert.That(plantLights, Is.Not.Empty, "the plant's room has hazard lights");
            var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles((raidMap.GridUid, grid));
            var plantDoors = KsRaidTileSystem.GetRoomDoors(raidMap, raidMap.Rooms[raidPower.PlantRoom], tiles).ConvertAll(door => door.Door);
            Assert.That(plantDoors, Has.Count.GreaterThan(0), "precondition: the plant's room has a door");
            Assert.That(plantLights, Has.Count.LessThanOrEqualTo(2 * plantDoors.Count), "at most one light per side of each door of the plant's room");
            foreach (var (_, tile) in plantLights)
            {
                Assert.That(
                    plantDoors.Exists(door => Reach(door, tile) <= KsRaidHazardLightSystem.JambReach),
                    Is.True,
                    $"the plant light at {tile} should be at a jamb of a door of the plant's room");
            }

            AssertAgainstWall(raidMapUid, plantLights, "the plant light");
            stock.AddRange(plantLights.Select(light => light.Uid));

            var doors = new List<Vector2i>();
            var doorQuery = SEntMan.AllEntityQueryEnumerator<Content.Shared.Doors.Components.DoorComponent, TransformComponent>();
            while (doorQuery.MoveNext(out _, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == raidMapUid)
                    doors.Add(mapSystem.TileIndicesFor(raidMap.GridUid, grid, transformComponent.Coordinates));
            }

            var hotLights = GetLights(raidMapUid, _hotLight);
            var breachLights = GetLights(raidMapUid, _breachLight);
            Assert.That(hazard.HotRooms, Is.Not.Empty, "precondition: the theme soaks a room");
            Assert.That(hazard.Breaches, Is.Not.Empty, "precondition: the theme breaches a room");
            Assert.That(hotLights.Count > 0, Is.EqualTo(hazard.HotRooms.Count > 0), "a light at the doors of the hot rooms, when there are any");
            Assert.That(breachLights.Count > 0, Is.EqualTo(hazard.Breaches.Count > 0), "and of the breaches");
            foreach (var (_, tile) in hotLights.Concat(breachLights))
            {
                Assert.That(doors.Exists(door => Reach(door, tile) <= KsRaidHazardLightSystem.JambReach), Is.True, $"the light at {tile} should be at a door's jamb");
            }

            // Both sides of a door are lit, so some light hangs on a hot room's own floor, which is reserved only
            // after its doors are marked.
            var hotRoomTiles = hazard.HotRooms.SelectMany(roomIndex => raidMap.Rooms[roomIndex].Tiles).ToHashSet();
            Assert.That(hotLights.Exists(light => hotRoomTiles.Contains(light.Tile)), Is.True, "a hot room's doors are lit from inside too");

            AssertAgainstWall(raidMapUid, hotLights, "a hot-room light");
            AssertAgainstWall(raidMapUid, breachLights, "a breach light");
            lit.AddRange(hotLights.Concat(breachLights).Select(light => light.Uid));
        });

        var powerSystem = Server.System<KsRaidPowerSystem>();
        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, "the generator should be there to switch"));
            await Pair.RunTicksSync(SettleTicks);
            await Server.WaitAssertion(() =>
            {
                Assert.That(lit.All(uid => IsOn(uid) == on), Is.True, $"every test hazard light should be {(on ? "lit" : "dark")}");
                Assert.That(
                    stock.All(uid => SComp<PoweredLightComponent>(uid).CurrentLit == on),
                    Is.True,
                    $"the stock hazard light should be {(on ? "shining" : "dark")} with the plant {(on ? "on" : "off")}");
            });
        }

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await Pair.RunTicksSync(1);
    }

    /// <summary>
    ///     Every light of a gate site of the outer zone (rows, doorways, throats) stands by one; every
    ///         checkpoint of the belt, whose data hangs lights on both sides, gets them on both sides of its passage
    ///         where there is a wall to hang on, and across the seeds some get both.
    /// </summary>
    [Test]
    public async Task TestGateSitesGetLightsOnTheSidesTheDataAsks()
    {
        var theme = SProtoMan.Index(_gatesTheme);
        var lighted = 0;
        var bothSided = 0;
        var litSites = 0;
        foreach (var seed in GateSeeds)
        {
            await KsRaidTestHelpers.LayOutTheme(Pair, theme, seed, MaxTicksPerDungeon, (built, _, raidMap, _) =>
            {
                if (!built)
                    return;

                var grid = SComp<MapGridComponent>(raidMap.Owner);
                SEntMan.System<KsRaidSecuritySystem>().Place(raidMap, (raidMap.Owner, grid), theme, new System.Random(seed));
                var security = SComp<KsRaidSecurityComponent>(raidMap.Owner);
                var gateLights = GetLights(raidMap.Owner, _gateLight);
                var checkpointLights = GetLights(raidMap.Owner, _checkpointLight);
                var outerSites = security.Fixtures.Where(fixture => fixture.Kind is KsRaidSecurityKind.RowGate or KsRaidSecurityKind.DoorwayGate or KsRaidSecurityKind.PassageGate).ToList();
                var checkpoints = security.Fixtures.Where(fixture => fixture.Kind == KsRaidSecurityKind.Checkpoint).ToList();
                Assert.That(outerSites.Count(fixture => fixture.Kind == KsRaidSecurityKind.DoorwayGate), Is.GreaterThan(0), $"seed {seed}: precondition: the theme places doorway gates");
                Assert.That(checkpoints, Is.Not.Empty, $"seed {seed}: precondition: the theme places checkpoints");
                Assert.That(gateLights, Has.Count.LessThanOrEqualTo(outerSites.Count), $"seed {seed}: at most one light per outer gate site");
                // By the standard a site has a light only where a jamb has a spot, so not every site is lit: each light
                // stands by a site (a jamb's spot is next to the row's end), and across the seeds some are lit.
                foreach (var light in gateLights)
                {
                    Assert.That(
                        outerSites.Exists(fixture => fixture.Tiles.Exists(tile => Reach(light.Tile, tile) <= 2)),
                        Is.True,
                        $"seed {seed}: a gate light at {light.Tile} stands by no gate site");
                }

                litSites += gateLights.Count;

                var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles((raidMap.Owner, grid));
                foreach (var fixture in checkpoints)
                {
                    var axis = KsRaidHazardLightSystem.GetApproachAxis(tiles, fixture.Tiles);
                    var offsets = checkpointLights
                        .Select(light => (light.Tile - fixture.Tiles[0]))
                        .Where(offset => Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) <= CheckpointReach)
                        .Select(offset => offset.X * axis.X + offset.Y * axis.Y)
                        .ToList();
                    Assert.That(offsets, Is.Not.Empty, $"seed {seed}: a light by the checkpoint at {fixture.Tiles[0]}");
                    if (offsets.Exists(offset => offset > 0) && offsets.Exists(offset => offset < 0))
                        bothSided++;
                }

                AssertAgainstWall(raidMap.Owner, gateLights.Concat(checkpointLights), $"seed {seed}: a gate light");
                lighted++;
            });
        }

        Assert.That(lighted, Is.GreaterThan(0), "precondition: some layout was built");
        Assert.That(litSites, Is.GreaterThan(0), "no gate site got a light");
        Assert.That(bothSided, Is.GreaterThan(0), "no checkpoint had a light on each side of its passage");
    }
}
