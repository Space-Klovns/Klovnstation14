#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Extraction.Golden;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Server.Light.Components;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Wall fittings on a raid with fissure breaches (wall bites, torn floor with lattice) and corridor lights on every
///         tile they may take, in the breached zone too: every one, once the raid is made, stands on floor and hangs
///         on a wall. Neither the void of a hole nor a bitten wall is one, and lattice is no floor.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidBreachSystem))]
public sealed class KsRaidBreachFittingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBreachFittingBeacon
  components:
  - type: Transform
    anchored: true

- type: entity
  id: KsTestBreachFittingEdge
  components:
  - type: Transform
    anchored: true
  - type: NpcTileDanger
    dangers: Void

- type: entity
  parent: [ KsBaseBusFitting, Poweredlight ]
  id: KsTestBreachFittingLight

- type: entityTable
  id: KsTestBreachFittingLights
  table: !type:AllSelector
    children:
    - id: KsTestBreachFittingLight

- type: ksRaidTheme
  id: KsTestRaidThemeBreachFittings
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
  zones:
  - maxDistanceFraction: 0.5
    lights: KsTestRaidWorkLights
    lightRollsPerRoom: 1
    corridorLights: KsTestBreachFittingLights
    corridorLightSpacing: 1
    breaches:
      minPerGroup: 3
      maxPerGroup: 3
      shape: Fissure
      largeChance: 0.3
      ragged: 0.5
      shapesPerAxis: 12
      wallBites: true
      edgeMarker: KsTestBreachFittingEdge
      minDetour: 8
      edgeChance: 1
      edgeTiles:
      - tile: Lattice
        weight: 1
  - powered: true
    corridorLights: KsTestBreachFittingLights
    corridorLightSpacing: 1
  - powered: true
";

    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeBreachFittings";
    private readonly EntProtoId _extractionPoint = "KsTestBreachFittingBeacon";

    private const string CorridorLight = "KsTestBreachFittingLight";

    private static readonly int[] Seeds = [1, 2, 3, 4, 5, 6];

    [Test]
    public async Task EveryWallFittingHangsOnAWallOverFloor()
    {
        var theme = SProtoMan.Index(_theme);
        var sawIsland = false;
        var sawFittings = false;
        var problems = new List<string>();
        foreach (var seed in Seeds)
        {
            var mapUid = await KsRaidGoldenGeneration.GenerateRaid(Pair, theme, _extractionPoint, seed);
            Assert.That(mapUid, Is.Not.Null, $"seed {seed}: no raid was made");

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid!.Value);
                var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
                sawIsland |= SEntMan.TryGetComponent<KsRaidHazardComponent>(mapUid.Value, out var hazardComponent)
                    && hazardComponent.Breaches.Any(breach => breach.Kind == KsRaidBreachKind.Island);
                problems.AddRange(FindStrandedFittings(grid).Select(problem => $"seed {seed}: {problem}"));
                if (hazardComponent != null)
                    problems.AddRange(FindFittingsOnHazardTiles(grid, hazardComponent).Select(problem => $"seed {seed}: {problem}"));
                sawFittings |= GetFittings(grid).Count > 0;
                SEntMan.DeleteEntity(mapUid.Value);
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(problems, Is.Empty, "wall fittings with nothing to hang on or stand on");
            Assert.That(sawIsland, Is.True, "over the seeds, an island was carved");
            Assert.That(sawFittings, Is.True, "over the seeds, wall fittings were placed");
        });
    }

    /// <summary>
    ///     The wall fittings on the grid: light fittings, tube or emergency. The map may be paused, so every one.
    /// </summary>
    private List<EntityUid> GetFittings(Entity<MapGridComponent> grid)
    {
        var fittings = new List<EntityUid>();
        var tubes = SEntMan.AllEntityQueryEnumerator<PoweredLightComponent, TransformComponent>();
        while (tubes.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner)
                fittings.Add(uid);
        }

        var emergency = SEntMan.AllEntityQueryEnumerator<EmergencyLightComponent, TransformComponent>();
        while (emergency.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == grid.Owner && !fittings.Contains(uid))
                fittings.Add(uid);
        }

        return fittings;
    }

    /// <summary>
    ///     Every corridor light standing on a tile a breach reserved (its island or its edge): they keep off them.
    /// </summary>
    private List<string> FindFittingsOnHazardTiles(Entity<MapGridComponent> grid, KsRaidHazardComponent hazardComponent)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var problems = new List<string>();
        foreach (var uid in GetFittings(grid))
        {
            // Only the corridor lights: a room's own lights are mapped with it, and the breach clears its band of them.
            if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != CorridorLight)
                continue;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, SEntMan.GetComponent<TransformComponent>(uid).Coordinates);
            if (hazardComponent.ReservedTiles.Any(reserved => reserved == tile))
                problems.Add($"{SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID} at {tile} stands on a tile a breach reserved");
        }

        return problems;
    }

    /// <summary>
    ///     Every wall fitting on the grid whose tile is no floor, or whose wall side (behind the way it faces) has no tile
    ///         with something hard anchored on it.
    /// </summary>
    private List<string> FindStrandedFittings(Entity<MapGridComponent> grid)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var turfSystem = SEntMan.System<TurfSystem>();
        var problems = new List<string>();
        foreach (var uid in GetFittings(grid))
        {
            var transformComponent = SEntMan.GetComponent<TransformComponent>(uid);
            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            var wall = tile + transformComponent.LocalRotation.GetDir().GetOpposite().ToIntVec();
            var name = SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;

            if (!mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef)
                || turfSystem.IsSpace(tileRef))
            {
                problems.Add($"{name} at {tile} stands on no floor");
            }

            var hasWall = mapSystem.TryGetTileRef(grid.Owner, grid.Comp, wall, out var wallRef)
                && !wallRef.Tile.IsEmpty
                && mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, wall)
                    .Any(anchoredUid => SEntMan.TryGetComponent<Robust.Shared.Physics.Components.PhysicsComponent>(anchoredUid, out var physicsComponent)
                        && physicsComponent.CanCollide
                        && physicsComponent.Hard);
            if (!hasWall)
                problems.Add($"{name} at {tile} has no wall at {wall}");
        }

        return problems;
    }
}
