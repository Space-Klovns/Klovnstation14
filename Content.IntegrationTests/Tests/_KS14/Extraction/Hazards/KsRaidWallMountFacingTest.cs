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
        var tileSystem = SEntMan.System<KsRaidTileSystem>();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tiles = tileSystem.ClassifyTiles(grid);
        var problems = new List<string>();
        var mounted = new HashSet<EntityUid>();
        count = 0;
        nonLights = 0;

        var wallMounts = SEntMan.AllEntityQueryEnumerator<WallMountComponent, TransformComponent>();
        while (wallMounts.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                mounted.Add(uid);
        }

        var lights = SEntMan.AllEntityQueryEnumerator<PoweredLightComponent, TransformComponent>();
        while (lights.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                mounted.Add(uid);
        }

        var emergency = SEntMan.AllEntityQueryEnumerator<EmergencyLightComponent, TransformComponent>();
        while (emergency.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                mounted.Add(uid);
        }

        foreach (var uid in mounted)
        {
            // The room templates are mapped content with fittings of their own: only what the theme's data placed.
            var name = SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
            if (name == null || !name.StartsWith(TestPrefix))
                continue;

            if (name == ArrowSign)
                continue;

            var transformComponent = SEntMan.GetComponent<TransformComponent>(uid);
            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            var facingAngle = transformComponent.LocalRotation;
            var isLight = SEntMan.HasComponent<PoweredLightComponent>(uid) || SEntMan.HasComponent<EmergencyLightComponent>(uid);
            if (SEntMan.TryGetComponent<WallMountComponent>(uid, out var wallMountComponent) && !isLight)
                facingAngle += wallMountComponent.Direction;

            var facing = facingAngle.GetCardinalDir().ToIntVec();
            count++;
            if (!isLight)
                nonLights++;

            var onWall = (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) != 0;
            if (onWall && !KsRaidTileSystem.IsWalkable(tiles, tile + facing))
                problems.Add($"{name} on the wall at {tile} faces {tile + facing}, which is no floor");
            else if (!onWall && (KsRaidTileSystem.GetFlags(tiles, tile - facing) & KsRaidTileFlags.Blocked) == 0)
                problems.Add($"{name} on the floor at {tile} has no wall behind it ({tile - facing})");
        }

        return problems;
    }
}
