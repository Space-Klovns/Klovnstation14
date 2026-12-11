#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Doors;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Doors.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Doors by area (mechanism test, own theme on the sectored test dungeon): after generation every airlock is the
///         one its area asks for, the doors of the gate and connector rooms the theme's gate airlock, none is lost or
///         doubled, and restyling a finished raid with other ids moves each door to the same tile and rotation.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidDoorSystem))]
public sealed class KsRaidDoorLookTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleDoorLook";
    private readonly ProtoId<KsRaidThemePrototype> _theme = "KsTestRaidThemeDoorLook";
    private readonly ProtoId<KsRaidThemePrototype> _swappedTheme = "KsTestRaidThemeDoorLookSwapped";

    private readonly EntProtoId _windoor = "KsTestDoorLookWindoor";
    private readonly EntProtoId _fullDoor = "KsTestDoorLookVault";

    private const float GenerationCapSeconds = 120f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: Windoor
  id: KsTestDoorLookWindoor

- type: entity
  parent: AirlockExternal
  id: KsTestDoorLookVault

- type: entity
  parent: Airlock
  id: KsTestDoorLookOuter

- type: entity
  parent: Airlock
  id: KsTestDoorLookBelt

- type: entity
  parent: Airlock
  id: KsTestDoorLookCore

- type: entity
  parent: Airlock
  id: KsTestDoorLookGate

- type: entity
  parent: Airlock
  id: KsTestDoorLookOuterB

- type: entity
  parent: Airlock
  id: KsTestDoorLookBeltB

- type: entity
  parent: Airlock
  id: KsTestDoorLookCoreB

- type: entity
  parent: Airlock
  id: KsTestDoorLookGateB

- type: ksRaidTheme
  id: KsTestRaidThemeDoorLook
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 30
  npcSafeDistance: 3
  gateAirlock: KsTestDoorLookGate
  zones:
  - ring: Outer
    minSectors: 1
    maxSectors: 2
    airlock: KsTestDoorLookOuter
  - ring: Outer
    minSectors: 1
    airlock: KsTestDoorLookOuter
  - ring: Belt
    airlock: KsTestDoorLookBelt
  - ring: Core
    airlock: KsTestDoorLookCore

# Only read for its ids: what the test restyles the finished raid with.
- type: ksRaidTheme
  id: KsTestRaidThemeDoorLookSwapped
  dungeon: KsTestDungeonSectored
  gateAirlock: KsTestDoorLookGateB
  zones:
  - ring: Outer
    airlock: KsTestDoorLookOuterB
  - ring: Outer
    airlock: KsTestDoorLookOuterB
  - ring: Belt
    airlock: KsTestDoorLookBeltB
  - ring: Core
    airlock: KsTestDoorLookCoreB

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleDoorLook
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
      - KsTestRaidThemeDoorLook
";

    private async Task<(Entity<KsRaidMapComponent> RaidMap, Entity<MapGridComponent> Grid)> Generate()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        var raidMap = new Entity<KsRaidMapComponent>(raidMapUid, SComp<KsRaidMapComponent>(raidMapUid));
        var gridUid = raidMap.Comp.GridUid;
        return (raidMap, new Entity<MapGridComponent>(gridUid, SComp<MapGridComponent>(gridUid)));
    }

    private Dictionary<Vector2i, (string Prototype, Angle Rotation)> ReadAirlocks(Entity<MapGridComponent> grid)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var airlocks = new Dictionary<Vector2i, (string, Angle)>();
        foreach (var uid in SEntMan.AllEntities<AirlockComponent>())
        {
            var transformComponent = SComp<TransformComponent>(uid);
            if (!transformComponent.Anchored || transformComponent.ParentUid != grid.Owner)
                continue;

            var tile = mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates);
            Assert.That(airlocks.TryAdd(tile, (SComp<MetaDataComponent>(uid).EntityPrototype!.ID, transformComponent.LocalRotation)),
                Is.True, $"two airlocks stand on {tile}");
        }

        return airlocks;
    }

    [Test]
    public async Task EveryAirlockHasTheLookOfItsArea()
    {
        var (raidMap, grid) = await Generate();
        await Server.WaitAssertion(() =>
        {
            var theme = SProtoMan.Index(_theme);
            var gateDoorTiles = raidMap.Comp.Gates.SelectMany(gate => new[] { gate.DoorA, gate.DoorB })
                .Concat(raidMap.Comp.Connectors.SelectMany(connector => new[] { connector.OuterDoor, connector.InnerDoor }))
                .ToHashSet();

            var airlocks = ReadAirlocks(grid);
            var zoned = Server.System<KsRaidTileSystem>().GetAirlocks(raidMap.Comp, grid).ToDictionary(airlock => airlock.Tile);
            var checkedGateDoors = 0;
            var checkedAreaDoors = 0;
            foreach (var (tile, (prototype, _)) in airlocks)
            {
                // Doors mapped inside the room templates are not the generator's doorways: left as mapped.
                if (!raidMap.Comp.DoorTiles.Contains(tile) && !gateDoorTiles.Contains(tile))
                    continue;

                if (gateDoorTiles.Contains(tile))
                {
                    checkedGateDoors++;
                    Assert.That(prototype, Is.EqualTo(theme.GateAirlock!.Value.Id), $"the door of a gate or connector room at {tile}");
                }
                else
                {
                    checkedAreaDoors++;
                    Assert.That(prototype, Is.EqualTo(theme.Zones[zoned[tile].Zone].Airlock!.Value.Id), $"the door at {tile}");
                }
            }

            Assert.That(checkedGateDoors, Is.GreaterThan(0), "precondition: no gate or connector door was checked");
            Assert.That(checkedAreaDoors, Is.GreaterThan(0), "precondition: no door of an area was checked");
            Assert.That(raidMap.Comp.DoorTiles, Is.Not.Empty, "the generator recorded no doorway");
            Assert.That(zoned.Count, Is.EqualTo(airlocks.Count), "an airlock belongs to no zone, so it was never restyled");
        });
    }

    [Test]
    public async Task RestylingKeepsEveryDoorsTileAndRotation()
    {
        var (raidMap, grid) = await Generate();
        await Server.WaitPost(() =>
        {
            // Doors come unturned, so turn each by what its tile says: a swap that forgot the turn would show.
            var turnedUids = SEntMan.AllEntities<AirlockComponent>().Where(uid => SComp<TransformComponent>(uid).Anchored).ToList();
            foreach (var uid in turnedUids)
            {
                var transformComponent = SComp<TransformComponent>(uid);
                transformComponent.LocalRotation = Angle.FromDegrees(90 * (1 + (int) transformComponent.LocalPosition.X % 3));
            }

            var before = ReadAirlocks(grid);
            var swapped = SProtoMan.Index(_swappedTheme);
            Server.System<KsRaidDoorSystem>().Restyle(raidMap, grid, swapped);
            var after = ReadAirlocks(grid);

            Assert.That(after.Keys, Is.EquivalentTo(before.Keys), "a door was lost or added");
            foreach (var (tile, (prototype, rotation)) in before)
            {
                if (!raidMap.Comp.DoorTiles.Contains(tile))
                {
                    Assert.That(after[tile].Prototype, Is.EqualTo(prototype), $"the mapped door at {tile} was swapped");
                    continue;
                }

                Assert.That(after[tile].Prototype, Is.Not.EqualTo(prototype), $"the door at {tile} was not swapped");
                Assert.That(after[tile].Rotation.EqualsApprox(rotation), Is.True, $"the door at {tile} was turned");
            }

            // The same theme again changes nothing.
            Server.System<KsRaidDoorSystem>().Restyle(raidMap, grid, swapped);
            Assert.That(ReadAirlocks(grid).Select(pair => (pair.Key, pair.Value.Prototype)),
                Is.EquivalentTo(after.Select(pair => (pair.Key, pair.Value.Prototype))));
        });
    }

    [Test]
    public async Task DoorsMappedInsideRoomsAreLeftAlone()
    {
        var (raidMap, grid) = await Generate();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var interiorTiles = raidMap.Comp.Rooms.SelectMany(room => room.Tiles)
                .Where(tile => !raidMap.Comp.DoorTiles.Contains(tile))
                .Take(2)
                .ToList();
            Assert.That(interiorTiles, Has.Count.EqualTo(2), "precondition: too few room tiles");

            // What a room template could map: a windoor and a full door, neither on a doorway the generator made.
            // Every door a template mapped, too, whatever the test atlas holds.
            var mapped = Server.System<KsRaidTileSystem>().GetAirlocks(raidMap.Comp, grid)
                .Where(airlock => !raidMap.Comp.DoorTiles.Contains(airlock.Tile))
                .Select(airlock => (Uid: airlock.Uid, Prototype: SComp<MetaDataComponent>(airlock.Uid).EntityPrototype!.ID))
                .ToList();
            foreach (var (tile, prototype) in new[] { (interiorTiles[0], _windoor), (interiorTiles[1], _fullDoor) })
            {
                var uid = SEntMan.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile));
                SEntMan.System<SharedTransformSystem>().AnchorEntity(uid);
                mapped.Add((uid, prototype));
            }

            Server.System<KsRaidDoorSystem>().Restyle(raidMap, grid, SProtoMan.Index(_swappedTheme));

            foreach (var (uid, prototype) in mapped)
            {
                Assert.That(SEntMan.EntityExists(uid), Is.True, $"the mapped {prototype} was replaced");
                Assert.That(SComp<MetaDataComponent>(uid).EntityPrototype!.ID, Is.EqualTo(prototype));
            }

            var restyled = 0;
            foreach (var airlock in Server.System<KsRaidTileSystem>().GetAirlocks(raidMap.Comp, grid))
            {
                if (mapped.Exists(pair => pair.Uid == airlock.Uid))
                    continue;

                restyled++;
                Assert.That(raidMap.Comp.DoorTiles, Does.Contain(airlock.Tile), $"a door at {airlock.Tile} is no doorway");
            }

            Assert.That(restyled, Is.GreaterThan(0), "precondition: no doorway door");
        });
    }
}
