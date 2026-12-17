#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Dressing;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Decals;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Procedural.Footprints;
using Content.Shared.Decals;
using Content.Shared.Maps;
using Content.Shared.Tiles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What comes with a placed thing (mechanism test, own prototypes on the gated test raid): the tile and decal a
///         footprint asks for are under every gate that has it, at the end of generation, with the grid locked after;
///         no other tile of the raid is changed; a gate without one gets nothing.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidFootprintSystem))]
public sealed class KsRaidFootprintTest : GameTest
{
    private readonly EntProtoId _footprintRule = "KsTestExtractionRuleFootprint";
    private readonly EntProtoId _footprintGate = "KsTestFootprintGate";
    private readonly EntProtoId _plainRule = KsRaidTestPrototypes.Ids.GatedRuleId;
    private readonly EntProtoId _plainGate = "KsTeslaGateBusFed";
    private readonly ProtoId<ContentTileDefinition> _footprintTile = "FloorTechMaintDark";
    private readonly ProtoId<DecalPrototype> _footprintDecal = "WarnBox";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTeslaGateBusFed
  id: KsTestFootprintGate
  components:
  - type: KsFloorFootprint
    tile: FloorTechMaintDark
    decals: [ WarnBox ]

- type: entity
  id: KsTestFootprintCatwalk
  components:
  - type: Transform
    anchored: true
  - type: Tag
    tags:
    - Catwalk

- type: entity
  id: KsTestFootprintFloorThing
  components:
  - type: Transform
    anchored: true
  - type: KsFloorFootprint
    tile: FloorTechMaintDark

- type: entity
  id: KsTestFootprintKeepingFloorThing
  components:
  - type: Transform
    anchored: true
  - type: KsFloorFootprint
    tile: FloorTechMaintDark
    clearCatwalk: false
    clearDecals: false

- type: ksRaidTheme
  id: KsTestRaidThemeFootprint
  dungeon: KsTestRaidConfigNarrow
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
  connectorSecurity:
    gate: KsTestFootprintGate
    shieldGenerator: KsTestRaidShieldGen
    shieldGeneratorWeight: 0
  zones:
  - maxDistanceFraction: 0.5
  - powered: true
    npcBudgetPerRoom: 3
    npcs:
    - entity: KsTestRaidNpcA
    loot: KsTestRaidLootTable
    lootRollsPerRoom: 3
  - powered: true

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleFootprint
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
      - KsTestRaidThemeFootprint
    - duration: 600
      themes:
      - KsTestRaidThemeFootprint
";

    /// <summary>
    ///     Runs <paramref name="check"/> on each finished raid map of the rule: its grid, and the tiles of the
    ///         anchored entities of <paramref name="gate"/> on it.
    /// </summary>
    private async Task ForEachRaid(EntProtoId rule, EntProtoId gate, Action<Entity<MapGridComponent>, List<Vector2i>> check)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, rule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
            var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
            await Pair.RunTicksSync(SettleTicks);

            await Server.WaitAssertion(() =>
            {
                var gridUid = SComp<KsRaidMapComponent>(raidMapUid).GridUid;
                var grid = new Entity<MapGridComponent>(gridUid, SComp<MapGridComponent>(gridUid));
                var mapSystem = SEntMan.System<SharedMapSystem>();
                var tiles = new List<Vector2i>();
                foreach (var uid in SEntMan.AllEntities<MetaDataComponent>())
                {
                    if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != gate.Id)
                        continue;

                    tiles.Add(mapSystem.TileIndicesFor(gridUid, grid.Comp, SComp<TransformComponent>(uid).Coordinates));
                }

                check(grid, tiles);
            });

            await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await Pair.RunTicksSync(1);
        }
    }

    [Test]
    public async Task TheTileAndDecalOfAFootprintAreUnderTheThingAtTheEnd()
    {
        var gates = 0;
        await ForEachRaid(_footprintRule, _footprintGate, (grid, gateTiles) =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var decalSystem = SEntMan.System<DecalSystem>();
            var footprintTileId = SProtoMan.Index(_footprintTile).TileId;

            Assert.That(SComp<ProtectedGridComponent>(grid.Owner).TilesLocked, Is.True, "the grid should be locked when generation is done");
            foreach (var tile in gateTiles)
            {
                gates++;
                Assert.That(mapSystem.GetTileRef(grid.Owner, grid.Comp, tile).Tile.TypeId, Is.EqualTo(footprintTileId),
                    $"the gate at {tile} should stand on its footprint's tile");

                var decals = decalSystem.GetDecalsIntersecting(grid.Owner, new Box2(tile, tile + new System.Numerics.Vector2(0.99f, 0.99f)));
                Assert.That(decals.Select(pair => pair.Decal.Id), Does.Contain(_footprintDecal.Id), $"the gate at {tile} should stand on its footprint's decal");
            }

            // Nothing else was re-floored: the footprint's tile is only where a gate is.
            var otherTiles = mapSystem.GetAllTiles(grid.Owner, grid.Comp)
                .Where(tileRef => tileRef.Tile.TypeId == footprintTileId && !gateTiles.Contains(tileRef.GridIndices))
                .ToList();
            Assert.That(otherTiles, Is.Empty, "no tile without a footprint should have the footprint's tile");
        });

        Assert.That(gates, Is.GreaterThan(0), "precondition: no gate was placed on any raid, so none was checked");
    }

    [Test]
    public async Task AThingWithoutAFootprintGetsNothing()
    {
        var gates = 0;
        await ForEachRaid(_plainRule, _plainGate, (grid, gateTiles) =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var decalSystem = SEntMan.System<DecalSystem>();
            var footprintTileId = SProtoMan.Index(_footprintTile).TileId;
            foreach (var tile in gateTiles)
            {
                gates++;
                Assert.That(mapSystem.GetTileRef(grid.Owner, grid.Comp, tile).Tile.TypeId, Is.Not.EqualTo(footprintTileId));
                var decals = decalSystem.GetDecalsIntersecting(grid.Owner, new Box2(tile, tile + new System.Numerics.Vector2(0.99f, 0.99f)));
                Assert.That(decals.Select(pair => pair.Decal.Id), Does.Not.Contain(_footprintDecal.Id));
            }
        });

        Assert.That(gates, Is.GreaterThan(0), "precondition: no gate was placed on any raid, so none was checked");
    }

    private readonly EntProtoId _catwalk = "KsTestFootprintCatwalk";
    private readonly EntProtoId _floorThing = "KsTestFootprintFloorThing";
    private readonly EntProtoId _keepingFloorThing = "KsTestFootprintKeepingFloorThing";
    private readonly ProtoId<ContentTileDefinition> _floor = "Plating";
    private readonly ProtoId<DecalPrototype> _stripe = "WarnLineW";

    /// <summary>
    ///     A thing that lays its own floor (a gate row across a hallway) takes the corridor's catwalk and stripes off
    ///         the tile it stands on, and leaves them either side; one that asks to keep them leaves them.
    /// </summary>
    [Test]
    public async Task AFloorLayingThingTakesTheCatwalkAndStripesOffItsTile()
    {
        var testMap = await Pair.CreateTestMap();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var decalSystem = SEntMan.System<DecalSystem>();
        var tiles = new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(2, 0) };
        var catwalks = new List<EntityUid>();

        await Server.WaitPost(() =>
        {
            foreach (var tile in tiles)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, tile, new Tile(SProtoMan.Index(_floor).TileId));
                var coordinates = mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile);
                catwalks.Add(SEntMan.SpawnEntity(_catwalk, coordinates));
                decalSystem.TryAddDecal(_stripe, new EntityCoordinates(testMap.Grid.Owner, tile), out _);
            }

            SEntMan.SpawnEntity(_floorThing, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tiles[1]));
            SEntMan.SpawnEntity(_keepingFloorThing, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tiles[2]));
            Server.System<KsRaidFootprintSystem>().Apply(testMap.Grid);
        });

        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(mapSystem.GetTileRef(testMap.Grid.Owner, testMap.Grid.Comp, tiles[1]).Tile.TypeId, Is.EqualTo(SProtoMan.Index(_footprintTile).TileId), "precondition: the thing laid its tile");
                Assert.That(SEntMan.Deleted(catwalks[0]), Is.False, "the catwalk beside the thing stays");
                Assert.That(SEntMan.Deleted(catwalks[1]), Is.True, "the catwalk under the thing goes");
                Assert.That(SEntMan.Deleted(catwalks[2]), Is.False, "a footprint that keeps the catwalk leaves it");
                Assert.That(CountStripes(testMap.Grid, tiles[0]), Is.EqualTo(1), "the stripe beside the thing stays");
                Assert.That(CountStripes(testMap.Grid, tiles[1]), Is.EqualTo(0), "the stripe under the thing goes");
                Assert.That(CountStripes(testMap.Grid, tiles[2]), Is.EqualTo(1), "a footprint that keeps decals leaves them");
            });
        });
    }

    private int CountStripes(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var bounds = new Box2(tile, tile + new System.Numerics.Vector2(0.99f, 0.99f));
        return SEntMan.System<DecalSystem>().GetDecalsIntersecting(grid.Owner, bounds).Count(pair => pair.Decal.Id == _stripe.Id);
    }
}
