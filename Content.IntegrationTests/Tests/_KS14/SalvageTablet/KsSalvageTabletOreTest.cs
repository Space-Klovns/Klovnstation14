#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.SalvageTablet;
using Content.Server.Stack;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Stacks;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Storage.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SalvageTablet;

/// <summary>
///     Ore counting toward S.P.A.M. tasks as it goes into an ore bag. The mechanism runs on the fixture's own ore, bags
///         and tasks; one test at the end checks the real ore bag is wired to it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSalvageTabletOreSystem))]
public sealed class KsSalvageTabletOreTest : KsSalvageTabletTestBase
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId RealTablet = "KsSalvageTablet";
    private static readonly EntProtoId RealOreBag = "OreBag";
    private static readonly EntProtoId RealBorgOreBag = "BorgOreBag";
    private static readonly EntProtoId RealOre = "SteelOre1";
    private readonly EntProtoId _allDealtTablet = "KsTestSalvageTabletOreAllDealt";
    private readonly EntProtoId _ore = "KsTestSalvageTabletOre";
    private readonly EntProtoId _bag = "KsTestSalvageTabletOreBag";
    private readonly EntProtoId _pack = "KsTestSalvageTabletPack";
    private readonly ProtoId<KsSalvageTaskPrototype> _oreTaskId = "KsTestSalvageTabletOreTask";
    private readonly ProtoId<KsSalvageTaskPrototype> _smallOreTaskId = "KsTestSalvageTabletSmallOreTask";

    // The bag has no MagnetPickup, so nothing moves ore behind a test's back.
    [TestPrototypes]
    private const string Prototypes = @"
- type: stack
  id: KsTestSalvageTabletOre
  name: stack-iron-ore # any existing name: the test is about counting, not the stack
  spawn: KsTestSalvageTabletOre
  maxCount: 50

- type: entity
  parent: BaseItem
  id: KsTestSalvageTabletOre
  components:
  - type: Item
    size: Tiny
  - type: Stack
    stackType: KsTestSalvageTabletOre
    count: 1

- type: entity
  parent: BaseStorageItem
  id: KsTestSalvageTabletOreBag
  components:
  - type: Clothing
    slots: [ belt ]
  - type: Item
    size: Normal # no smaller than what it holds, as StorageSizeArbitrageTest requires
  - type: Storage
    maxItemSize: Normal
    grid:
    - 0,0,9,3
  - type: KsSalvageTabletOreBag
  - type: ItemSlots
    slots:
      ks_salvage_tablet:
        whitelist:
          components:
          - KsSalvageTablet
  - type: ContainerContainer
    containers:
      storagebase: !type:Container
        ents: []
      ks_salvage_tablet: !type:ContainerSlot

- type: entity
  parent: BaseStorageItem
  id: KsTestSalvageTabletPack
  components:
  - type: Item
    size: Huge # bigger than what it holds, as StorageSizeArbitrageTest requires
  - type: Clothing
    slots: [ back ]
  - type: Storage
    maxItemSize: Normal
    grid:
    - 0,0,7,3

# More slots than there are tasks, so every task on offer is dealt.
- type: entity
  parent: KsSalvageTablet
  id: KsTestSalvageTabletOreAllDealt
  components:
  - type: KsSalvageTablet
    taskSlots: 50

- type: ksSalvageTask
  id: KsTestSalvageTabletOreTask
  name: ks-salvage-tablet-task-iron
  icon: KsTestSalvageTabletOre
  objective: !type:KsSalvageOreObjective
    stack: KsTestSalvageTabletOre
  minAmount: 100
  maxAmount: 100
  duration: 5
  weight: 1000000000

- type: ksSalvageTask
  id: KsTestSalvageTabletSmallOreTask
  name: ks-salvage-tablet-task-iron
  icon: KsTestSalvageTabletOre
  objective: !type:KsSalvageOreObjective
    stack: KsTestSalvageTabletOre
  minAmount: 2
  maxAmount: 2
  weight: 1000000000
";

    private Task<Scene> SetUpAsync(EntProtoId? tablet = null) => SetUpSceneAsync(SalvageId, tablet ?? RealTablet);

    private int OreProgress(Scene scene, ProtoId<KsSalvageTaskPrototype> taskId)
    {
        return Account(scene).Comp.Tasks.First(task => task.Task == taskId).Progress;
    }

    private void LogInAndTrack(Scene scene, ProtoId<KsSalvageTaskPrototype> taskId)
    {
        var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
        Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True, "precondition: the salvager logs in");
        Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), taskId), Is.True, "precondition: the task is dealt and can be tracked");
    }

    /// <summary>
    ///     A bag of the fixture's own kind, worn on the belt when there is a wearer and on the floor otherwise.
    /// </summary>
    private EntityUid SpawnBag(Scene scene, EntityUid? wearerUid)
    {
        var bagUid = SEntMan.SpawnEntity(_bag, scene.Coordinates);
        if (wearerUid is { } wearer)
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearer, bagUid, "belt", silent: true, force: true), Is.True, "precondition: the bag fits the belt");

        return bagUid;
    }

    private EntityUid SpawnOre(Scene scene) => SEntMan.SpawnEntity(_ore, scene.Coordinates);

    private void Bag(EntityUid bagUid, EntityUid oreUid)
    {
        Assert.That(SEntMan.System<SharedStorageSystem>().Insert(bagUid, oreUid, out _), Is.True, "precondition: the ore goes in the bag");
    }

    /// <summary>
    ///     Out of the bag and back in.
    /// </summary>
    private void Rebag(EntityUid bagUid, EntityUid oreUid)
    {
        SEntMan.System<SharedTransformSystem>().DropNextTo(oreUid, bagUid);
        Bag(bagUid, oreUid);
    }

    private void ClipTablet(EntityUid bagUid, Scene scene)
    {
        var slot = SEntMan.GetComponent<KsSalvageTabletOreBagComponent>(bagUid).Slot;
        Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(bagUid, slot, scene.TabletUid, scene.UserUid), Is.True, "precondition: the tablet fits the bag's slot");
    }

    /// <summary>
    ///     Ore counts as it enters a bag that has the tablet attached, and each unit only once: ore bagged while no
    ///         tablet counted for the bag is still fresh, and counts when it is bagged again with one.
    /// </summary>
    [Test]
    public async Task OreInABagWithTheTabletCountsOnce()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            LogInAndTrack(scene, _oreTaskId);

            // On the floor, so nobody holds it.
            var bagUid = SpawnBag(scene, wearerUid: null);
            var firstOreUid = SpawnOre(scene);
            Bag(bagUid, firstOreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.Zero, "Ore must not count while no tablet is attached to the bag or carried by its holder.");

            ClipTablet(bagUid, scene);

            // Merges into the stack already in the bag.
            Bag(bagUid, SpawnOre(scene));
            Assert.That(SEntMan.GetComponent<StorageComponent>(bagUid).Container.ContainedEntities, Has.Count.EqualTo(1), "precondition: the second unit merged into the first");
            Assert.That(SEntMan.GetComponent<StackComponent>(firstOreUid).Count, Is.EqualTo(2), "precondition: the first stack holds both units");
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Ore merged into a stack in the bag must count.");

            // Out and back in: only the unit that was bagged before the tablet is still fresh.
            Rebag(bagUid, firstOreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(2), "Ore bagged while no tablet counted for the bag must count when it is bagged with one.");

            Rebag(bagUid, firstOreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(2), "Ore that was counted must not count again.");
        });
    }

    /// <summary>
    ///     A tablet needn't be clipped to the bag: ore counts for a tablet carried by whoever holds the bag.
    /// </summary>
    [Test]
    public async Task OreCountsForATabletTheBagsHolderCarries()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            LogInAndTrack(scene, _oreTaskId);

            var bagUid = SpawnBag(scene, scene.UserUid);
            Bag(bagUid, SpawnOre(scene));
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Ore bagged by someone carrying the tablet must count.");
        });
    }

    /// <summary>
    ///     Ore bagged while a logged-in tablet counts for the bag is spent even if no task wanted it then: tracking the
    ///         task afterwards and bagging the ore again doesn't count it.
    /// </summary>
    [Test]
    public async Task OreBaggedBeforeTrackingNeverCounts()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True);

            var bagUid = SpawnBag(scene, scene.UserUid);
            var oreUid = SpawnOre(scene);
            Bag(bagUid, oreUid);

            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _oreTaskId), Is.True);
            Rebag(bagUid, oreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.Zero, "Ore bagged with a logged-in tablet, before the task was tracked, must not count when it is bagged again.");

            Bag(bagUid, SpawnOre(scene));
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Fresh ore must count once the task is tracked.");
        });
    }

    /// <summary>
    ///     A tablet counts from anywhere on its holder, a backpack included, and an account counts ore once however
    ///         many of its tablets the holder carries.
    /// </summary>
    [Test]
    public async Task OreCountsOnceForTabletsCarriedAnywhere()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            LogInAndTrack(scene, _oreTaskId);

            var packUid = SEntMan.SpawnEntity(_pack, scene.Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(scene.UserUid, packUid, "back", silent: true, force: true), Is.True);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(packUid, scene.TabletUid, out _), Is.True, "precondition: the tablet fits the backpack");

            var bagUid = SpawnBag(scene, scene.UserUid);
            Bag(bagUid, SpawnOre(scene));
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Ore must count for a tablet in its holder's backpack.");

            // A second tablet on the same account, in a hand.
            var secondTabletUid = SEntMan.SpawnEntity(RealTablet, scene.Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(scene.UserUid, secondTabletUid), Is.True);
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin((secondTabletUid, SEntMan.GetComponent<KsSalvageTabletComponent>(secondTabletUid)), scene.UserUid), Is.True);
            Bag(bagUid, SpawnOre(scene));
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(2), "Ore must count once for an account, however many of its tablets are carried.");
        });
    }

    /// <summary>
    ///     Ore bagged where no tablet counts (another crew member's bag) isn't spent: it counts when a salvager carrying
    ///         a tablet bags it, and only then.
    /// </summary>
    [Test]
    public async Task OreBaggedWithNoTabletCountingStaysFresh()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            LogInAndTrack(scene, _oreTaskId);

            var oreUid = SpawnOre(scene);
            var otherUid = SEntMan.SpawnEntity(Human, scene.Coordinates);
            Bag(SpawnBag(scene, otherUid), oreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.Zero, "Ore bagged by someone with no tablet must not count.");

            var bagUid = SpawnBag(scene, scene.UserUid);
            Rebag(bagUid, oreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Ore bagged where no tablet counted must count when a salvager bags it.");

            Rebag(bagUid, oreUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "Ore that was counted must not count again.");
        });
    }

    /// <summary>
    ///     Splitting a stack shares its spent units between the halves rather than copying them to both, so fresh units
    ///         merged into spent ore still count.
    /// </summary>
    [Test]
    public async Task SplittingOreKeepsItsFreshUnits()
    {
        var scene = await SetUpAsync();

        await Server.WaitAssertion(() =>
        {
            var stackSystem = SEntMan.System<StackSystem>();
            LogInAndTrack(scene, _oreTaskId);

            var bagUid = SpawnBag(scene, scene.UserUid);
            var spentUid = SpawnOre(scene);
            Bag(bagUid, spentUid);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(1), "precondition: the first unit is spent");
            SEntMan.System<SharedTransformSystem>().DropNextTo(spentUid, scene.UserUid);

            // One spent unit and four fresh ones, outside any bag.
            var freshUid = SpawnOre(scene);
            stackSystem.SetCount((freshUid, SEntMan.GetComponent<StackComponent>(freshUid)), 4);
            Assert.That(SEntMan.GetComponent<StackComponent>(freshUid).Count, Is.EqualTo(4), "precondition: four fresh units");
            Assert.That(stackSystem.TryMergeStacks(freshUid, spentUid, out var merged), Is.True);
            Assert.That(merged, Is.EqualTo(4));

            var splitUid = stackSystem.Split(spentUid, 2, scene.Coordinates);
            Assert.That(splitUid, Is.Not.Null);

            Bag(bagUid, spentUid);
            Bag(bagUid, splitUid!.Value);
            Assert.That(OreProgress(scene, _oreTaskId), Is.EqualTo(5), "Every fresh unit must count once after a split, and only the spent one must not.");
        });
    }

    /// <summary>
    ///     Ore that finished a task stays counted for the task dealt in its place.
    /// </summary>
    [Test]
    public async Task OreThatFinishedATaskDoesNotCountForTheNext()
    {
        var scene = await SetUpAsync(_allDealtTablet);

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            LogInAndTrack(scene, _smallOreTaskId);

            var bagUid = SpawnBag(scene, wearerUid: null);
            ClipTablet(bagUid, scene);

            Bag(bagUid, SpawnOre(scene));
            Bag(bagUid, SpawnOre(scene));
            var next = Account(scene).Comp.Tasks.FirstOrDefault(task => task.Task == _smallOreTaskId);
            Assert.That(next, Is.Not.Null, "The finished task must be dealt again.");
            Assert.That(next!.Tracked, Is.False);
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _smallOreTaskId), Is.True);

            foreach (var stored in SEntMan.GetComponent<StorageComponent>(bagUid).Container.ContainedEntities.ToArray())
            {
                Rebag(bagUid, stored);
            }

            Assert.That(OreProgress(scene, _smallOreTaskId), Is.Zero, "Ore that finished a task must not count again for the next one.");
        });
    }

    /// <summary>
    ///     The real ore bag is wired to the mechanism: its slot takes the tablet, and ore put in with the tablet clipped on
    ///         is spent. No task is needed, as ore is spent whenever a S.P.A.M. counts for the bag.
    /// </summary>
    [Test]
    public async Task TheRealOreBagSpendsRealOre()
    {
        var scene = await SetUpSceneAsync(SalvageId, RealTablet, loggedIn: true);

        await Server.WaitAssertion(() =>
        {
            var bagUid = SEntMan.SpawnEntity(RealOreBag, scene.Coordinates);
            var oreUid = SEntMan.SpawnEntity(RealOre, scene.Coordinates);
            var slot = SEntMan.GetComponent<KsSalvageTabletOreBagComponent>(bagUid).Slot;
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(bagUid, slot, scene.TabletUid, scene.UserUid), Is.True, "The tablet must fit the real bag's slot.");

            Bag(bagUid, oreUid);
            var stackComponent = SEntMan.GetComponent<StackComponent>(oreUid);
            Assert.That(stackComponent.Count, Is.GreaterThan(0));
            Assert.That(SEntMan.System<KsSalvageTabletOreSystem>().GetSpent((oreUid, stackComponent)), Is.EqualTo(stackComponent.Count),
                "Ore put into the real ore bag with a logged-in tablet clipped on must be spent.");
        });
    }

    /// <summary>
    ///     The ore bag's S.P.A.M. slot is a partial prototype: merged in, it must leave what upstream gave the bag in
    ///         place, and the borg's bag, which inherits it, gets both.
    /// </summary>
    [Test]
    public async Task TheOreBagPartialKeepsUpstreamsComponentsAndAddsTheTabletSlot()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = Server.ResolveDependency<IComponentFactory>();
            var prototypeManager = Server.ResolveDependency<IPrototypeManager>();
            foreach (var bagId in new[] { RealOreBag, RealBorgOreBag })
            {
                var bagPrototype = prototypeManager.Index(bagId);
                Assert.That(bagPrototype.TryGetComponent<KsSalvageTabletOreBagComponent>(out _, factory), Is.True, $"{bagId} must take a S.P.A.M. tablet.");

                var bagUid = SEntMan.SpawnEntity(bagId, MapCoordinates.Nullspace);
                Assert.That(SEntMan.System<ItemSlotsSystem>().TryGetSlot(bagUid, "ks_salvage_tablet", out _), Is.True, $"{bagId} must have the tablet slot.");
                Assert.That(bagPrototype.TryGetComponent<StorageComponent>(out var storageComponent, factory), Is.True, $"{bagId} must keep its upstream storage.");
                Assert.That(storageComponent!.Whitelist, Is.Not.Null, $"{bagId} must keep its upstream storage whitelist.");
                Assert.That(bagPrototype.TryGetComponent<MagnetPickupComponent>(out _, factory), Is.True, $"{bagId} must keep its upstream magnet.");
            }
        });
    }
}
