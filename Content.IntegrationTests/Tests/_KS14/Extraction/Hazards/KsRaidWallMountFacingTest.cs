#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Light.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Light.Components;
using Content.Shared.Wall;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Whatever raid generation mounts on a wall is mounted the right way round: turned towards the side it is used from.
///         Mechanism, on test data: a raid with a turret console, door signs, breaches and corridor lights is made from
///         several seeds, and every <see cref="WallMountComponent"/> or light fitting on the grid either stands on a wall
///         tile and faces a walkable one (a console, a sign), or stands on a walkable tile with a wall behind it (a
///         light). Without that a console faces into its wall, and nobody can use it.
/// </summary>
[TestFixture]
public sealed class KsRaidWallMountFacingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestWallMountBeacon
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestWallMountEdge
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Void

- type: entity
  id: KsTestWallMountSign
  components:
  - type: WallMount
  - type: Transform

# Its rotation points the arrow, not the face: the one wall mount that is not checked for facing.
- type: entity
  id: KsTestWallMountArrowSign
  components:
  - type: WallMount
  - type: Transform

# What an extinguisher cabinet is to the generator: a wall mount, spawned where the layer says.
- type: entity
  id: KsTestWallMountCabinet
  components:
  - type: WallMount
  - type: Transform

- type: entityTable
  id: KsTestWallMountCabinets
  table: !type:AllSelector
    children:
    - id: KsTestWallMountCabinet

# The narrow dungeon with a wall mount layer like the live themes' (upstream's, as it is), hanging cabinets on the walls around rooms.
- type: dungeonConfig
  id: KsTestWallMountLayer
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsCorridorNetworkDunGen
    width: 1
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:WallMountDunGen
    prob: 0.5
    contents: KsTestWallMountCabinets
    tile: FloorSteel
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel

- type: ksRaidTheme
  id: KsTestWallMountLayerTheme
  dungeon: KsTestWallMountLayer
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  zones:
  - powered: true

# The narrow dungeon with a wall mount layer like the live themes' (upstream's, as it is), hanging cabinets on the walls around rooms.
- type: entity
  id: KsTestWallMountLoot
  components:
  - type: Transform

- type: entityTable
  id: KsTestWallMountLootTable
  table: !type:AllSelector
    children:
    - id: KsTestWallMountLoot

- type: entity
  parent: KsRaidTurretLaser
  id: KsTestWallMountTurret

- type: entity
  parent: KsRaidTurretConsole
  id: KsTestWallMountConsole

- type: entity
  parent: [ KsBaseBusFitting, Poweredlight ]
  id: KsTestWallMountLight

- type: entityTable
  id: KsTestWallMountLights
  table: !type:AllSelector
    children:
    - id: KsTestWallMountLight

- type: ksRaidTheme
  id: KsTestRaidThemeWallMounts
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
  turretControl:
    console: KsTestWallMountConsole
    warningSign: KsTestWallMountSign
    directionSign: KsTestWallMountArrowSign
    roomSign: KsTestWallMountSign
  zones:
  - maxDistanceFraction: 0.5
    corridorLights: KsTestWallMountLights
    corridorLightSpacing: 2
    hotRooms:
      source: KsRaidHotSource
      loot: KsTestWallMountLootTable
      doorSign: KsTestWallMountSign
      minPerGroup: 2
      maxPerGroup: 2
      minFreeTiles: 8
    breaches:
      minPerGroup: 3
      maxPerGroup: 3
      shape: Fissure
      doorSign: KsTestWallMountSign
      wallBites: true
      edgeMarker: KsTestWallMountEdge
      edgeChance: 1
      edgeTiles:
      - tile: Lattice
        weight: 1
  - corridorLights: KsTestWallMountLights
    corridorLightSpacing: 2
    turrets:
      turret: KsTestWallMountTurret
      minPerGroup: 4
      maxPerGroup: 4
      minSpacing: 4
      clearance: 6
  - powered: true
";

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeWallMounts";
    private readonly ProtoId<KsRaidThemePrototype> _layerTheme = "KsTestWallMountLayerTheme";
    private readonly EntProtoId _extractionPoint = "KsTestWallMountBeacon";

    private const string TestPrefix = "KsTestWallMount";

    private const string ArrowSign = "KsTestWallMountArrowSign";

    private static readonly int[] Seeds = [1, 2, 3, 4, 5, 6];

    [Test]
    public async Task EveryWallMountedThingFacesTheSideItIsUsedFrom()
    {
        var theme = SProtoMan.Index(_theme);
        var problems = new List<string>();
        var checkedCount = 0;
        var checkedNonLights = 0;

        foreach (var seed in Seeds)
        {
            var mapUid = await KsRaidGoldenGeneration.GenerateRaid(Pair, theme, _extractionPoint, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: no raid was made");

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                var found = FindProblems(grid, out var count, out var nonLights);
                checkedCount += count;
                checkedNonLights += nonLights;
                problems.AddRange(found.Select(problem => $"seed {seed}: {problem}"));
                SEntMan.DeleteEntity(mapUid.Value);
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(problems, Is.Empty, "wall mounts turned the wrong way");
            Assert.That(checkedCount, Is.GreaterThan(0), "over the seeds, wall mounts were placed");
            Assert.That(checkedNonLights, Is.GreaterThan(0), "over the seeds, something besides lights was mounted");
        });
    }

    private List<string> FindProblems(Entity<MapGridComponent> grid, out int count, out int nonLights)
    {
        return KsRaidWallMountFacing.FindProblems(SEntMan, grid, out count, out nonLights, prefix: TestPrefix, skipIdPrefix: ArrowSign);
    }

    /// <summary>
    ///     Upstream's wall mount layer hangs everything unturned, facing south, and a room template can be mapped
    ///         facing a wall. Every <see cref="WallMountComponent"/> on the grid is checked, whatever placed it, and the raid
    ///         turned them to face a floor, and the layer did hang cabinets.
    /// </summary>
    [Test]
    public async Task ADungeonLayerHangsMountsFacingTheFloor()
    {
        var result = await Check(_layerTheme);

        Assert.Multiple(() =>
        {
            Assert.That(result.Problems, Is.Empty, "a wall mount faces no floor");
            Assert.That(result.Cabinets, Is.GreaterThan(0), "the layer hung no cabinets");
        });
    }

    private int CountCabinets(Entity<MapGridComponent> grid)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<WallMountComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent, out var metaData))
        {
            if (transformComponent.GridUid == grid.Owner && metaData.EntityPrototype?.ID == "KsTestWallMountCabinet")
                count++;
        }

        return count;
    }

    private async Task<(List<string> Problems, int Cabinets)> Check(ProtoId<KsRaidThemePrototype> themeId)
    {
        var theme = SProtoMan.Index(themeId);
        var problems = new List<string>();
        var cabinets = 0;

        foreach (var seed in Seeds)
        {
            var mapUid = await KsRaidGoldenGeneration.GenerateRaid(Pair, theme, _extractionPoint, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: no raid was made");

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                var found = KsRaidWallMountFacing.FindProblems(SEntMan, grid, out _, out _);
                cabinets += CountCabinets(grid);
                problems.AddRange(found.Select(problem => $"{themeId} seed {seed}: {problem}"));
                SEntMan.DeleteEntity(mapUid.Value);
            });
        }

        foreach (var group in problems.GroupBy(problem => problem.Split(": ")[1].Split(' ')[0]))
        {
            TestContext.Out.WriteLine($"{themeId}: {group.Count()} of {group.Key} wrong, e.g. {group.First()}");
        }

        return (problems, cabinets);
    }
}
