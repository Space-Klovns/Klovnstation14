#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Population.Containers;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Loot;
using Content.Shared.Item;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Mechanism: a zone's loot goes into the containers of its rooms (<see cref="KsRaidLootContainers"/>). On a theme
///         that adds a locker, a crate and a cabinet to every room: loot ends up inside both kinds of container, none
///         is over a container's capacity or the zone's limit, and it is stamped as loot like any on the floor. A zone
///         with no container data keeps all of its loot on the floor. Which containers are fit is checked directly:
///         an item, a locked or welded one, a machine, a mob or a disposal unit never takes loot.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidLootContainerSystem))]
public sealed class KsRaidLootContainerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRoomLootItem
  components:
  - type: Transform
  - type: Item
    size: Tiny
  - type: StaticPrice
    price: 10

- type: entityTable
  id: KsTestRoomLootItemTable
  table: !type:AllSelector
    children:
    - id: KsTestRoomLootItem

# Room for one thing only.
- type: entity
  parent: CrateGeneric
  id: KsTestRoomLootLocker
  components:
  - type: EntityStorage
    capacity: 1

- type: entity
  parent: CrateGeneric
  id: KsTestRoomLootCrate

- type: entity
  parent: filingCabinet
  id: KsTestRoomLootCabinet
  components:
  - type: Storage
    grid:
    - 0,0,0,0

- type: entity
  parent: filingCabinet
  id: KsTestRoomLootBag
  components:
  - type: Item
    size: Normal

- type: entity
  parent: CrateGenericSteel
  id: KsTestRoomLootWeldableCrate

- type: entity
  parent: CrateGeneric
  id: KsTestRoomLootLockedCrate
  components:
  - type: Lock
    locked: true

- type: ksRaidTheme
  id: KsTestRaidThemeLootContainers
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 14
  zones:
  - maxDistanceFraction: 0.15
  - maxDistanceFraction: 0.6
  - loot: KsTestRoomLootItemTable
    lootRollsPerRoom: 20
    lootContainers:
      share: 1
      maxItemsPerContainer: 2
      generated:
      - prototype: KsTestRoomLootLocker
        chancePerRoom: 1
      - prototype: KsTestRoomLootCabinet
        chancePerRoom: 1
      - prototype: KsTestRoomLootCrate
        chancePerRoom: 1

# The same raid with no container data: the loot lies where it always did.
- type: ksRaidTheme
  id: KsTestRaidThemeLootFloor
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  npcSafeDistance: 14
  zones:
  - maxDistanceFraction: 0.15
  - maxDistanceFraction: 0.6
  - loot: KsTestRoomLootItemTable
    lootRollsPerRoom: 5

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleLootContainers
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeLootContainers

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleLootFloor
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 1
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeLootFloor
";

    private readonly ProtoId<KsRaidThemePrototype> _containerTheme = "KsTestRaidThemeLootContainers";
    private readonly EntProtoId _rule = "KsTestExtractionRuleLootContainers";
    private readonly EntProtoId _floorRule = "KsTestExtractionRuleLootFloor";
    private readonly EntProtoId _lootPrototype = "KsTestRoomLootItem";
    private readonly EntProtoId _locker = "KsTestRoomLootLocker";
    private readonly EntProtoId _crate = "KsTestRoomLootCrate";
    private readonly EntProtoId _cabinet = "KsTestRoomLootCabinet";
    private readonly EntProtoId _bag = "KsTestRoomLootBag";
    private readonly EntProtoId _weldableCrate = "KsTestRoomLootWeldableCrate";
    private readonly EntProtoId _lockedCrate = "KsTestRoomLootLockedCrate";
    private readonly EntProtoId _disposalUnit = "DisposalUnit";
    private readonly EntProtoId _mob = "KsTestRaidMob";

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     One raid of the container theme carries every check, as a raid takes most of the test's time.
    /// </summary>
    [Test]
    public async Task LootGoesIntoTheRoomsContainers()
    {
        await ForEachRaid(_rule, raidMap =>
        {
            CheckLootGoesIntoBothKinds(raidMap);
            CheckCapacityAndLimit(raidMap);
            CheckContainedLootIsStamped(raidMap);
            CheckOnlyFitContainersAreFound(raidMap);
        });
    }

    private void CheckLootGoesIntoBothKinds(Entity<KsRaidMapComponent> raidMap)
    {
        var entityStorage = 0;
        var storage = 0;
        var floor = 0;
        {
            var containerSystem = Server.System<SharedContainerSystem>();
            var fitSystem = Server.System<KsRaidLootContainerSystem>();
            foreach (var loot in GetLoot(raidMap.Owner))
            {
                if (!containerSystem.TryGetContainingContainer((loot, null, null), out var container))
                {
                    floor++;
                    continue;
                }

                var owner = container.Owner;
                Assert.That(fitSystem.TryGetKind(owner, out _), Is.True, $"loot was put in {SEntMan.ToPrettyString(owner)}, which is no fit container");
                Assert.That(SEntMan.HasComponent<ItemComponent>(owner), Is.False, "loot was put in an item");

                if (SEntMan.HasComponent<EntityStorageComponent>(owner))
                    entityStorage++;
                else if (SEntMan.HasComponent<StorageComponent>(owner))
                    storage++;
            }
        }

        TestContext.Out.WriteLine($"loot in entity storage {entityStorage}, in storage {storage}, on the floor {floor}");
        Assert.That(entityStorage, Is.Positive, "no loot went into a locker or crate");
        Assert.That(storage, Is.Positive, "no loot went into a cabinet");
    }

    private void CheckCapacityAndLimit(Entity<KsRaidMapComponent> raidMap)
    {
        var lockers = 0;
        var cabinets = 0;
        var floor = 0;
        {
            var limit = SProtoMan.Index(_containerTheme).Zones[2].LootContainers!.MaxItemsPerContainer;
            var containerSystem = Server.System<SharedContainerSystem>();
            var loot = GetLoot(raidMap.Owner);
            floor += loot.Count(uid => !containerSystem.IsEntityInContainer(uid));

            foreach (var (uid, storageComponent) in GetOf<EntityStorageComponent>(raidMap.Owner))
            {
                var held = storageComponent.Contents.ContainedEntities.Count(contained => loot.Contains(contained));
                Assert.That(held, Is.LessThanOrEqualTo(limit), $"{SEntMan.ToPrettyString(uid)} holds more loot than the zone's limit");
                Assert.That(storageComponent.Contents.ContainedEntities.Count, Is.LessThanOrEqualTo(storageComponent.Capacity), $"{SEntMan.ToPrettyString(uid)} is over capacity");
                if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _locker.Id)
                {
                    lockers++;
                    Assert.That(held, Is.LessThanOrEqualTo(1), "the one-item locker holds more than one");
                }
            }

            foreach (var (uid, storageComponent) in GetOf<StorageComponent>(raidMap.Owner))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != _cabinet.Id)
                    continue;

                cabinets++;
                var held = storageComponent.Container.ContainedEntities.Count(contained => loot.Contains(contained));
                Assert.That(held, Is.LessThanOrEqualTo(1), "the one-cell cabinet holds more than one item");
            }
        }

        Assert.That(lockers, Is.Positive, "no locker was added, so nothing was checked");
        Assert.That(cabinets, Is.Positive, "no cabinet was added, so nothing was checked");
        Assert.That(floor, Is.Positive, "the containers could not take every item, so some must have fallen back to the floor");
    }

    private void CheckContainedLootIsStamped(Entity<KsRaidMapComponent> raidMap)
    {
        var inContainers = 0;
        {
            var containerSystem = Server.System<SharedContainerSystem>();
            foreach (var loot in GetLoot(raidMap.Owner))
            {
                if (!containerSystem.IsEntityInContainer(loot))
                    continue;

                inContainers++;
                var lootComponent = SEntMan.GetComponent<KsRaidLootComponent>(loot);
                Assert.That(lootComponent.LootUnits, Is.Positive, "loot in a container has no loot units");
                Assert.That(lootComponent.UnitPrice, Is.Positive, "loot in a container has no price");
                Assert.That(Server.System<KsSharedRaidLootSystem>().GetSaleValue(loot), Is.Positive);
            }
        }

        Assert.That(inContainers, Is.Positive, "no loot was in a container, so nothing was checked");
    }

    [Test]
    public async Task ZoneWithoutContainerDataKeepsItsLootOnTheFloor()
    {
        var seen = 0;
        await ForEachRaid(_floorRule, raidMap =>
        {
            var containerSystem = Server.System<SharedContainerSystem>();
            foreach (var loot in GetLoot(raidMap.Owner))
            {
                seen++;
                Assert.That(containerSystem.IsEntityInContainer(loot), Is.False, "loot is in a container in a zone with no container data");
            }
        });

        Assert.That(seen, Is.Positive, "no loot was placed, so nothing was checked");
    }

    private void CheckOnlyFitContainersAreFound(Entity<KsRaidMapComponent> raidMap)
    {
        {
            var grid = (raidMap.Comp.GridUid, SComp<MapGridComponent>(raidMap.Comp.GridUid));
            var room = raidMap.Comp.Rooms.First(candidate => candidate.Tiles.Count > 0);
            var coordinates = Server.System<SharedMapSystem>().GridTileToLocal(grid.GridUid, grid.Item2, room.Tiles[0]);

            var fit = new[] { _locker, _crate, _cabinet }.Select(id => SEntMan.SpawnEntity(id, coordinates)).ToList();
            var unfit = new[] { _bag, _lockedCrate, _disposalUnit, _mob }.Select(id => SEntMan.SpawnEntity(id, coordinates)).ToList();
            var welded = SEntMan.SpawnEntity(_weldableCrate, coordinates);
            Server.System<Content.Shared.Tools.Systems.WeldableSystem>().SetWeldedState(welded, true);
            unfit.Add(welded);
            var open = SEntMan.SpawnEntity(_crate, coordinates);
            Server.System<SharedEntityStorageSystem>().OpenStorage(open);
            unfit.Add(open);

            var settings = new KsRaidLootContainers { Share = 1f };
            var pool = Server.System<KsRaidLootContainerSystem>().GatherPool(grid, new[] { room.Tiles[0] }, settings);
            var found = pool.Containers.Select(container => container.Uid).ToHashSet();

            foreach (var uid in fit)
            {
                Assert.That(found, Does.Contain(uid), $"{SEntMan.ToPrettyString(uid)} is a fit container and was not found");
            }

            foreach (var uid in unfit)
            {
                Assert.That(found, Does.Not.Contain(uid), $"{SEntMan.ToPrettyString(uid)} is not fit and was found");
            }
        }
    }

    /// <summary>
    ///     The loot the population put on a raid map: stamped when the raid opened, so found by its stamp.
    /// </summary>
    private List<EntityUid> GetLoot(EntityUid mapUid)
    {
        var loot = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<KsRaidLootComponent, MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var metaDataComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid && metaDataComponent.EntityPrototype?.ID == _lootPrototype.Id)
                loot.Add(uid);
        }

        return loot;
    }

    private List<(EntityUid, T)> GetOf<T>(EntityUid mapUid) where T : IComponent
    {
        var found = new List<(EntityUid, T)>();
        var query = SEntMan.AllEntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out var component, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                found.Add((uid, component));
        }

        return found;
    }

    /// <summary>
    ///     Runs the rule and calls <paramref name="check"/> on the map of its raid once it is open.
    /// </summary>
    private async Task ForEachRaid(EntProtoId ruleId, Action<Entity<KsRaidMapComponent>> check)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        await Server.WaitAssertion(() =>
        {
            var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            check((mapUid, SComp<KsRaidMapComponent>(mapUid)));
        });
    }
}
