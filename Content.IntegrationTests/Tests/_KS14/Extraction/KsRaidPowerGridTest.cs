#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Maps;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A raid with the district power grid (<c>power.grid</c>), on the sectored test dungeon with the chain's live
///         machines: one strip per district, every bus load following its own district's relay, and what darkens what
///         when a relay, the generator or the trunk's lead is switched or cut. Mechanism tests on a theme of this
///         fixture's own; the machines are the live chain's, as their lag is what makes the grid work.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPowerGridSystem))]
public sealed partial class KsRaidPowerGridTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeGrid
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 20
  npcSafeDistance: 3
  power:
    generator: KsRaidPlantGeneratorHv
    injector: KsRaidBusRelay
    cable: CableApcExtension
    remoteSwitchWindow: 6
    grid:
      trunkCable: KsRaidCableHv
      leadCable: KsRaidCableHvLead
      feederCable: KsRaidCableMv
      substation: KsRaidSubstation
      apc: KsRaidApc
      relay: KsRaidBusRelay
      roomSign: SignElectricalMed
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Outer
    sectorWeight: 2
    maxSectors: 2
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    substation: false
  - ring: Belt
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Core
    powered: true
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleGrid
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
      - KsTestRaidThemeGrid
";

    private readonly EntProtoId _rule = "KsTestExtractionRuleGrid";
    private readonly ProtoId<Content.Shared._KS14.Extraction.Themes.KsRaidThemePrototype> _theme = "KsTestRaidThemeGrid";
    private static readonly EntProtoId LeadCable = "KsRaidCableHvLead";
    private static readonly ProtoId<ContentTileDefinition> Plating = "Plating";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 180f;

    /// <summary>
    ///     The most ticks to wait for a chain to settle (battery fill or drain, relay switching). Far above the lag
    ///         measured at the live sizes; a wait ends as soon as its condition holds, so the cap only matters on failure.
    /// </summary>
    private const int SettleCapTicks = 1200;

    /// <summary>
    ///     Runs ticks until <paramref name="condition"/> (evaluated on the server) holds, up to <see cref="SettleCapTicks"/>.
    ///         The caller asserts afterwards, so a timeout reads as the assertion's own failure.
    /// </summary>
    private async Task WaitUntil(Func<bool> condition)
    {
        for (var tick = 0; tick < SettleCapTicks; tick++)
        {
            var holds = false;
            await Server.WaitPost(() => holds = condition());
            if (holds)
                return;

            await Pair.RunTicksSync(1);
        }
    }

    private async Task<EntityUid> MakeRaid(int seed, EntProtoId? rule = null, ProtoId<Content.Shared._KS14.Extraction.Themes.KsRaidThemePrototype>? theme = null)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, rule ?? _rule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, [(SProtoMan.Index(theme ?? _theme), seed)]);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await WaitUntil(() => SComp<KsRaidPowerGridComponent>(raidMapUid).Strips.Values.All(strip => IsDistrictLive(raidMapUid, strip)
            && AllPowered(LoadsOf(raidMapUid, strip.Channel))));
        return raidMapUid;
    }

    /// <summary>
    ///     Deletes the lead cable on the strip's lead tile.
    /// </summary>
    private Task CutLead(EntityUid raidMapUid, KsRaidStrip strip)
    {
        return Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var anchored = SEntMan.System<SharedMapSystem>().GetAnchoredEntitiesEnumerator(raidMap.GridUid, grid, strip.LeadTile!.Value);
            var leads = new List<EntityUid>();
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == LeadCable.Id)
                    leads.Add(uid.Value);
            }

            Assert.That(leads, Is.Not.Empty, $"the lead tile {strip.LeadTile} of the {KsRaidDistricts.GetName(strip.District)} strip should hold a lead cable");
            foreach (var lead in leads)
            {
                SEntMan.DeleteEntity(lead);
            }
        });
    }

    private bool IsDistrictLive(EntityUid raidMapUid, KsRaidStrip strip)
    {
        return SEntMan.System<KsPowerBusSystem>().IsLive(raidMapUid, strip.Channel);
    }

    /// <summary>
    ///     The bus loads of the map that follow <paramref name="channel"/>.
    /// </summary>
    private List<EntityUid> LoadsOf(EntityUid raidMapUid, int channel)
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<KsPowerBusLoadComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var loadComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == raidMapUid && loadComponent.BusChannel == channel)
                found.Add(uid);
        }

        return found;
    }

    private bool AllPowered(List<EntityUid> loads)
    {
        var receiverSystem = SEntMan.System<SharedPowerReceiverSystem>();
        return loads.All(uid => receiverSystem.IsPowered(uid));
    }

    private bool NonePowered(List<EntityUid> loads)
    {
        var receiverSystem = SEntMan.System<SharedPowerReceiverSystem>();
        return loads.All(uid => !receiverSystem.IsPowered(uid));
    }

    private async Task AssertOnlyDark(EntityUid raidMapUid, KsRaidPowerGridComponent gridComponent, int darkDistrict, string what)
    {
        await WaitUntil(() => gridComponent.Strips.All(pair => pair.Key == darkDistrict
            ? !IsDistrictLive(raidMapUid, pair.Value) && NonePowered(LoadsOf(raidMapUid, pair.Value.Channel))
            : IsDistrictLive(raidMapUid, pair.Value) && AllPowered(LoadsOf(raidMapUid, pair.Value.Channel))));
        await Server.WaitAssertion(() =>
        {
            foreach (var (district, strip) in gridComponent.Strips)
            {
                var loads = LoadsOf(raidMapUid, strip.Channel);
                Assert.That(loads, Is.Not.Empty, $"{what}: the {KsRaidDistricts.GetName(district)} should have bus loads to follow its relay");
                if (district == darkDistrict)
                {
                    Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, $"{what}: the {KsRaidDistricts.GetName(district)} bus should be down");
                    Assert.That(NonePowered(loads), Is.True, $"{what}: no load of the {KsRaidDistricts.GetName(district)} should have power");
                }
                else
                {
                    Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, $"{what}: the {KsRaidDistricts.GetName(district)} bus should be up");
                    Assert.That(AllPowered(loads), Is.True, $"{what}: every load of the {KsRaidDistricts.GetName(district)} should have power");
                }
            }
        });
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    public async Task EveryDistrictHasAStripThatFeedsItsLoads(int seed)
    {
        var raidMapUid = await MakeRaid(seed);
        await Server.WaitAssertion(() => AssertEveryDistrictHasOneStripOfRealMachines(raidMapUid, seed));
        await Server.WaitAssertion(() => AssertEveryBusLoadFollowsItsDistrict(raidMapUid));
        await Server.WaitAssertion(() => AssertStripTilesAreBarePlatingAndCanBeWalkedTo(raidMapUid));
    }

    private void AssertEveryDistrictHasOneStripOfRealMachines(EntityUid raidMapUid, int seed)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        Assert.That(gridComponent.Strips.ContainsKey(KsRaidDistricts.Core), Is.True, "the core should have a strip");
        Assert.That(gridComponent.Strips.Values.Select(strip => strip.Channel).Distinct().Count(), Is.EqualTo(gridComponent.Strips.Count), "every strip should have a channel of its own");
        Assert.That(gridComponent.Strips.ContainsKey(KsRaidDistricts.Belt), Is.True, "the belt should have a strip");

        for (var sector = 0; sector < raidMap.Sectors.Count; sector++)
        {
            var wanted = SProtoMan.Index(raidMap.Theme).Zones[raidMap.Sectors[sector].Zone].Substation;
            Assert.That(gridComponent.Strips.ContainsKey(sector), Is.EqualTo(wanted), $"sector {sector} should have a strip exactly if its zone asks for one");
        }

        TestContext.Out.WriteLine($"seed {seed}: districts {string.Join(", ", gridComponent.Strips.Keys.Select(KsRaidDistricts.GetName))}, {gridComponent.TrunkTiles.Count} trunk tiles, attempts {raidMap.Attempts}");
        foreach (var strip in gridComponent.Strips.Values)
        {
            Assert.That(SEntMan.EntityExists(strip.Substation) && SEntMan.EntityExists(strip.Apc) && SEntMan.EntityExists(strip.Relay), Is.True, "a strip should have all three machines");
            Assert.That(raidMap.Rooms[strip.Room].Tiles, Does.Contain(strip.Tiles[0]).And.Contain(strip.Tiles[1]).And.Contain(strip.Tiles[2]), "a strip should stand on its room's floor");
            Assert.That(SComp<KsPowerBusSourceComponent>(strip.Relay).Channel, Is.EqualTo(strip.Channel), "a relay should feed its district's channel");
        }

        Assert.That(SComp<KsRaidPowerComponent>(raidMapUid).Injector, Is.EqualTo(gridComponent.Strips[KsRaidDistricts.Core].Relay), "the core's relay is the plant's injector");
    }

    private void AssertEveryBusLoadFollowsItsDistrict(EntityUid raidMapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var grid = SComp<MapGridComponent>(raidMap.GridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();

        var seenChannels = new HashSet<int>();
        var query = SEntMan.AllEntityQueryEnumerator<KsPowerBusLoadComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var loadComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || transformComponent.GridUid != raidMap.GridUid)
                continue;

            var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, transformComponent.Coordinates);
            var expected = gridComponent.DistrictOfTile.TryGetValue(tile, out var district) && gridComponent.Strips.TryGetValue(district, out var strip)
                ? strip.Channel
                : 0;
            Assert.That(loadComponent.BusChannel, Is.EqualTo(expected), $"{SEntMan.ToPrettyString(uid)} at {tile} should follow the channel of its district");
            seenChannels.Add(loadComponent.BusChannel);
        }

        Assert.That(seenChannels, Does.Contain(0), "some load should follow the core");
        Assert.That(seenChannels.Count, Is.GreaterThanOrEqualTo(3), "loads should follow several districts' relays");
    }

    private void AssertStripTilesAreBarePlatingAndCanBeWalkedTo(EntityUid raidMapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var grid = SComp<MapGridComponent>(raidMap.GridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var plating = tileDefinitionManager[Plating.Id].TileId;
        var walkable = SEntMan.System<KsRaidTileSystem>().ClassifyTiles((raidMap.GridUid, grid));

        foreach (var strip in gridComponent.Strips.Values)
        {
            var onPlating = strip.Tiles.Concat(strip.LeadTile is { } lead ? [lead] : []).ToList();
            foreach (var tile in onPlating)
            {
                Assert.That(mapSystem.GetTileRef(raidMap.GridUid, grid, tile).Tile.TypeId, Is.EqualTo(plating), $"{tile} of the {KsRaidDistricts.GetName(strip.District)} strip should be bare plating");
            }

            // Something a mob can stand on beside each machine, outside the strip: the cable and the machine can be reached.
            foreach (var machineTile in new[] { strip.Tiles[0], strip.Tiles[2] })
            {
                var reachable = KsRaidTileSystem.Neighbours.Any(offset => !strip.Tiles.Contains(machineTile + offset)
                    && (KsRaidTileSystem.GetFlags(walkable, machineTile + offset) & KsRaidTileFlags.Free) != 0
                    && raidMap.Distance.ContainsKey(machineTile + offset));
                Assert.That(reachable, Is.True, $"the machine at {machineTile} should have reachable floor beside it");
            }
        }
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    public async Task OneRelaySwitchedOffDarkensOnlyItsDistrict(int seed)
    {
        var raidMapUid = await MakeRaid(seed);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        await AssertOnlyDark(raidMapUid, gridComponent, int.MinValue, "at the start");

        var switchSystem = Server.System<KsPowerSwitchSystem>();
        foreach (var strip in gridComponent.Strips.Values.ToList())
        {
            await Server.WaitPost(() => switchSystem.SetOn(strip.Relay, false));
            await AssertOnlyDark(raidMapUid, gridComponent, strip.District, "after switching its relay off");
            await Server.WaitPost(() => switchSystem.SetOn(strip.Relay, true));
            await AssertOnlyDark(raidMapUid, gridComponent, int.MinValue, "after switching its relay back on");
        }
    }

    [Test]
    public async Task TheGeneratorSwitchedOffDarkensEveryDistrict()
    {
        var raidMapUid = await MakeRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var generatorUid = SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value;
        var switchSystem = Server.System<KsPowerSwitchSystem>();

        await Server.WaitPost(() => switchSystem.SetOn(generatorUid, false));
        await WaitUntil(() => gridComponent.Strips.Values.All(strip => !IsDistrictLive(raidMapUid, strip)));
        await Server.WaitAssertion(() =>
        {
            foreach (var strip in gridComponent.Strips.Values)
            {
                Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, $"the {KsRaidDistricts.GetName(strip.District)} bus should be down");
            }

            Assert.That(SEntMan.System<KsRaidPowerSystem>().IsPowered(raidMapUid), Is.False, "the map's power is the core's");
        });

        await Server.WaitPost(() => switchSystem.SetOn(generatorUid, true));
        await AssertOnlyDark(raidMapUid, gridComponent, int.MinValue, "after switching the generator back on");
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    public async Task CuttingTheLeadDarkensOnlyTheStripsBelowIt(int seed)
    {
        var raidMapUid = await MakeRaid(seed);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var strip = gridComponent.Strips.Values.OrderBy(candidate => candidate.District).First(candidate => candidate.LeadTile != null);

        await CutLead(raidMapUid, strip);

        await WaitUntil(() => !IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsDistrictLive(raidMapUid, strip), Is.False, "cutting the lead should put its district down");
            Assert.That(IsDistrictLive(raidMapUid, gridComponent.Strips[KsRaidDistricts.Core]), Is.True, "the core stays up");
        });

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            SEntMan.SpawnAtPosition(LeadCable, mapSystem.GridTileToLocal(raidMap.GridUid, grid, strip.LeadTile!.Value));
        });

        await WaitUntil(() => IsDistrictLive(raidMapUid, strip));
        await Server.WaitAssertion(() => Assert.That(IsDistrictLive(raidMapUid, strip), Is.True, "mending the lead should bring its district back"));
    }
}
