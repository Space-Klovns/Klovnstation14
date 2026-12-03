#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.CrewVehicle.Interior;
using Content.Server.Engineering.Components;
using Content.Server.Power.Components;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared._KS14.RCD;
using Content.Shared.DoAfter;
using Content.Shared.Lock;
using Content.Shared.Stacks;
using Content.Shared.Tiles;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Nothing is built inside a crew vehicle: each case is run inside an interior, and again outside as the control,
///         where the same action has to work.
/// </summary>
[TestOf(typeof(KsCrewVehicleNoBuildSystem))]
public sealed class KsCrewVehicleNoBuildTest : InteractionTest
{
    private const string Wall = "Wall";
    private const string Girder = "Girder";
    private const string Anchorable = "KsCrewVehicleNoBuildTestAnchorable";
    private const string Structure = "KsCrewVehicleNoBuildTestStructure";
    private const string Flatpack = "KsCrewVehicleNoBuildTestFlatpack";
    private const string Sandbags = "KsCrewVehicleNoBuildTestSandbags";
    private const string SandbagPile = "KsCrewVehicleNoBuildTestSandbagPile";
    private const string Bag = "ClothingBackpack"; // takes an item used on it, as any bag or crate on the floor does
    private const string Coil = "KsCrewVehicleNoBuildTestCoil";
    private const string Carpet = "KsCrewVehicleNoBuildTestCarpet";
    private const string Barrier = "KsCrewVehicleNoBuildTestBarrier";
    /// <summary>
    ///     How far ahead of the server the client predicts, standing in for latency.
    /// </summary>
    private const int PredictedAheadTicks = 8;

    private readonly EntProtoId Hull = "KsCrewVehicleNoBuildTestHull";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsCrewVehicleNoBuildTestHull
  components:
  - type: KsCrewVehicleInterior
    interiorPath: /Maps/Test/_KS14/CrewVehicle/basic.yml
    doorways:
      left:
        offset: -1,0
      right:
        offset: 1,0

- type: entity
  id: KsCrewVehicleNoBuildTestAnchorable
  components:
  - type: Physics
  - type: Anchorable
    delay: 0

- type: stack
  id: KsCrewVehicleNoBuildTestCoilStack
  name: stack-lv-cable
  spawn: KsCrewVehicleNoBuildTestCoil
  maxCount: 10

- type: stack
  id: KsCrewVehicleNoBuildTestSandbagStack
  name: stack-cloth
  spawn: KsCrewVehicleNoBuildTestSandbagPile
  maxCount: 10

- type: stack
  id: KsCrewVehicleNoBuildTestCarpetStack
  name: stack-cloth
  spawn: KsCrewVehicleNoBuildTestCarpet
  maxCount: 10

# What every placer below puts down: anchored, and in the way of nothing.
- type: entity
  id: KsCrewVehicleNoBuildTestStructure
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        layer:
        - MachineLayer
        mask:
        - MachineMask
        hard: true

- type: entity
  parent: BaseItem
  id: KsCrewVehicleNoBuildTestFlatpack
  components:
  - type: Flatpack
    entity: KsCrewVehicleNoBuildTestStructure

- type: entity
  parent: BaseItem
  id: KsCrewVehicleNoBuildTestSandbags
  components:
  - type: KsPlaceOnTile
    prototype: KsCrewVehicleNoBuildTestStructure

# Sandbags as they are in game: a stack, built at once so that a predicted build shows at once.
- type: entity
  parent: BaseItem
  id: KsCrewVehicleNoBuildTestSandbagPile
  components:
  - type: Stack
    stackType: KsCrewVehicleNoBuildTestSandbagStack
    count: 5
  - type: KsPlaceOnTile
    prototype: KsCrewVehicleNoBuildTestStructure
    doAfter: 0

- type: entity
  parent: BaseItem
  id: KsCrewVehicleNoBuildTestCoil
  components:
  - type: Stack
    stackType: KsCrewVehicleNoBuildTestCoilStack
    count: 5
  - type: CablePlacer
    cablePrototypeID: KsCrewVehicleNoBuildTestStructure
    overTile: true

- type: entity
  parent: BaseItem
  id: KsCrewVehicleNoBuildTestCarpet
  components:
  - type: Stack
    stackType: KsCrewVehicleNoBuildTestCarpetStack
    count: 5
  - type: SpawnAfterInteract
    prototype: KsCrewVehicleNoBuildTestStructure

# Deployed by locking it, which anchors it, as a security barrier is.
- type: entity
  id: KsCrewVehicleNoBuildTestBarrier
  components:
  - type: Transform
    anchored: false
  - type: Physics
    bodyType: Dynamic
    canCollide: false
  - type: Fixtures
    fixtures:
      barrier:
        shape:
          !type:PhysShapeCircle
          radius: 0.45
        layer:
        - WallLayer
  - type: DeployableBarrier
    fixture: barrier
  - type: Lock
    locked: false
";

    private EntityUid _interiorMap;
    private EntityUid _interiorGrid;

    /// <summary>
    ///     Loads a vehicle's interior; with <paramref name="inside"/>, puts the player and the target tile in it, on the
    ///         interior floor (which covers tiles (0, 0) to (4, 5)).
    /// </summary>
    private async Task PlaceAsync(bool inside)
    {
        await Server.WaitPost(() =>
        {
            var hull = SEntMan.Spawn(Hull, new MapCoordinates(new Vector2(10f, 10f), MapId));
            var vehicle = new Entity<KsCrewVehicleInteriorComponent>(hull, SEntMan.GetComponent<KsCrewVehicleInteriorComponent>(hull));
            Assert.That(SEntMan.System<KsCrewVehicleInteriorSystem>().EnsureInterior(vehicle, out var interiorMap), Is.True);
            _interiorMap = interiorMap!.Value;
            _interiorGrid = SEntMan.AllEntities<MapGridComponent>()
                .Single(grid => SEntMan.GetComponent<TransformComponent>(grid).MapUid == _interiorMap)
                .Owner;

            if (!inside)
                return;

            Transform.SetCoordinates(SPlayer, new EntityCoordinates(_interiorGrid, new Vector2(1.5f, 1.5f)));
            TargetCoords = SEntMan.GetNetCoordinates(new EntityCoordinates(_interiorGrid, new Vector2(2.5f, 1.5f)));
        });

        await RunTicks(5);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ConstructingAWall(bool inside)
    {
        await PlaceAsync(inside);

        await StartConstruction(Wall);
        await InteractUsing(Steel, 2);

        if (!inside)
        {
            Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null, "the control: the steel went into the girder");
            ClientAssertPrototype(Girder, Target);
            return;
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Not.Null, "the steel was not used");
            var built = SEntMan.AllEntities<MetaDataComponent>()
                .Where(entity => SEntMan.GetComponent<TransformComponent>(entity).MapUid == _interiorMap)
                .Count(entity => entity.Comp.EntityPrototype?.ID == Girder);
            Assert.That(built, Is.Zero, "no girder was built inside");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task AnchoringWithAWrench(bool inside)
    {
        await PlaceAsync(inside);

        await SpawnTarget(Anchorable);
        AssertAnchored(false);
        await InteractUsing(Wrench);
        AssertAnchored(!inside);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PlacingAFloorTile(bool inside)
    {
        await PlaceAsync(inside);

        await Server.WaitAssertion(() =>
        {
            // An empty tile beside the interior's floor, or beside the outside grid's.
            var gridUid = inside ? _interiorGrid : MapData.Grid.Owner;
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var allowed = SEntMan.System<FloorTileSystem>().CanPlaceTile(gridUid, gridComponent, new Vector2i(6, 1), out _);
            Assert.That(allowed, Is.EqualTo(!inside));
        });
    }

    [Test]
    public async Task RcdsAreBlockedInside()
    {
        await PlaceAsync(inside: true);

        await Server.WaitAssertion(() =>
        {
            var noBuildZoneSystem = SEntMan.System<KsNoBuildZoneSystem>();
            Assert.That(noBuildZoneSystem.IsBlocked(SEntMan.GetComponent<MapComponent>(_interiorMap).MapId, out var message), Is.True);
            Assert.That(message, Is.EqualTo(KsCrewVehicleNoBuildSystem.NoBuildMessage));
            Assert.That(noBuildZoneSystem.IsBlocked(MapId, out _), Is.False, "the control: the outside map is not blocked");
        });
    }

    private int CountStructures()
    {
        return SEntMan.AllEntities<MetaDataComponent>().Count(entity => entity.Comp.EntityPrototype?.ID == Structure);
    }

    /// <summary>
    ///     Clicks the target tile with a fresh <paramref name="itemPrototype"/> in hand, as a player clicks the floor.
    /// </summary>
    private async Task ClickTileWith(string itemPrototype)
    {
        await PlaceInHands(itemPrototype);
        await Interact(null, TargetCoords);
    }

    /// <summary>
    ///     Every way an item puts an anchored structure down, inside a vehicle (refused, told why, and the item kept) and
    ///         outside it as the control (built).
    /// </summary>
    [TestCase(Sandbags, true)]
    [TestCase(Sandbags, false)]
    [TestCase(Coil, true)]
    [TestCase(Coil, false)]
    [TestCase(Carpet, true)]
    [TestCase(Carpet, false)]
    public async Task PlacingAStructureFromAnItem(string item, bool inside)
    {
        await PlaceAsync(inside);

        // The control clicks relative to the grid, as a client does: the cable and spawn-on-click placers find the grid
        //      from the click's parent, and the test map's default is relative to the map.
        if (!inside)
            TargetCoords = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.Grid.Owner, 1.5f, 0.5f));

        await ClickTileWith(item);

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountStructures(), Is.EqualTo(inside ? 0 : 1),
                inside ? "nothing was built inside the vehicle" : "the control: it builds outside");
            if (inside)
                Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Not.Null, "the item was not used up");
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task UnpackingAFlatpack(bool inside)
    {
        await PlaceAsync(inside);

        await SpawnTarget(Flatpack);
        await InteractUsing("Multitool");

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountStructures(), Is.EqualTo(inside ? 0 : 1),
                inside ? "nothing was unpacked inside the vehicle" : "the control: it unpacks outside");
            Assert.That(SEntMan.EntityExists(STarget), Is.EqualTo(inside), "the flatpack is kept when it is refused, used up when it is not");
        });
    }

    /// <summary>
    ///     A coil used on something that takes it still does that inside a vehicle: only a click that would have laid
    ///         cable is refused. Another coil takes it by merging the stacks, which is the click that a refusal made
    ///         before the target got it would break, and the same coil clicked on the floor is the control.
    /// </summary>
    [TestCase(Coil)]
    [TestCase(Carpet)]
    [TestCase(SandbagPile)]
    public async Task AnItemUsedOnSomethingThatTakesItStillDoesThat(string item)
    {
        await PlaceAsync(true);

        await SpawnTarget(item);
        var targetCountBefore = SEntMan.GetComponent<StackComponent>(STarget!.Value).Count;

        // Placing one in hand and clicking the one on the floor with it.
        await InteractUsing(item);

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountStructures(), Is.Zero, "nothing was built");
            var stacks = SEntMan.AllEntities<StackComponent>()
                .Where(entity => SEntMan.GetComponent<MetaDataComponent>(entity).EntityPrototype?.ID == item)
                .ToList();
            Assert.That(stacks, Has.Count.EqualTo(1), "the two stacks merged into one: the click reached the target");
            Assert.That(stacks[0].Comp.Count, Is.GreaterThan(targetCountBefore), "and it holds what both did");
        });
    }

    /// <summary>
    ///     A placeable stack used on a bag on the floor goes into the bag inside a vehicle as it does outside: only a click
    ///         that would put the structure down is refused.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task APlaceableItemIsStillPutIntoABagInsideAVehicle(bool inside)
    {
        await PlaceAsync(inside);
        if (!inside)
            TargetCoords = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.Grid.Owner, 1.5f, 0.5f));

        var bag = await SpawnTarget(Bag);
        var pile = await PlaceInHands(SandbagPile);
        await Interact();

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountStructures(), Is.Zero, "nothing was built");
            Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null, "the stack left the hand");
            Assert.That(SEntMan.System<SharedContainerSystem>().TryGetContainingContainer(ToServer(pile), out var container), Is.True,
                "the stack went into a container");
            Assert.That(container!.Owner, Is.EqualTo(ToServer(bag)), "the bag");
        });
    }

    /// <summary>
    ///     A refused build is refused on the builder's client too: it never shows a structure, a do-after or a stack that
    ///         is a cost short, which the next state would put back. Outside a vehicle the same click shows one at once, which
    ///         is what proves the watch can see it.
    /// </summary>
    [TestCase(SandbagPile, true)]
    [TestCase(SandbagPile, false)]
    [TestCase(Sandbags, true)]
    [TestCase(Sandbags, false)]
    public async Task ARefusedBuildIsNotPredicted(string item, bool inside)
    {
        await PlaceAsync(inside);
        if (!inside)
            TargetCoords = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.Grid.Owner, 1.5f, 0.5f));

        var held = await PlaceInHands(item);
        var heldCount = SEntMan.TryGetComponent<StackComponent>(ToServer(held), out var heldStack) ? heldStack.Count : 0;

        var configurationManager = Client.ResolveDependency<IConfigurationManager>();
        var oldBias = 0;
        await Client.WaitPost(() =>
        {
            oldBias = configurationManager.GetCVar(CVars.NetPredictTickBias);
            configurationManager.SetCVar(CVars.NetPredictTickBias, PredictedAheadTicks);
        });

        var predicted = false;
        try
        {
            await RunTicks(PredictedAheadTicks * 2);
            await PressKey(EngineKeyFunctions.Use, coordinates: TargetCoords);

            // Long enough for the do-after to end, and for the server's answer to come back.
            for (var tick = 0; tick < (int)STiming.TickRate * 3; tick++)
            {
                await RunTicks(1);
                await Client.WaitPost(() =>
                {
                    var structures = CEntMan.AllEntities<MetaDataComponent>().Count(entity => entity.Comp.EntityPrototype?.ID == Structure);
                    var doAfters = CEntMan.TryGetComponent<DoAfterComponent>(CPlayer, out var doAfterComponent)
                        ? doAfterComponent.DoAfters.Count
                        : 0;
                    var stackCount = CEntMan.TryGetComponent<StackComponent>(ToClient(held), out var clientStack) ? clientStack.Count : 0;
                    if (structures > 0 || doAfters > 0 || stackCount != heldCount)
                        predicted = true;
                });
            }
        }
        finally
        {
            await Client.WaitPost(() => configurationManager.SetCVar(CVars.NetPredictTickBias, oldBias));
        }

        Assert.That(predicted, Is.EqualTo(!inside), inside
            ? "the client showed a build the server refused"
            : "the control: the client shows the build it is about to be given");

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountStructures(), Is.EqualTo(inside ? 0 : 1), inside ? "the server built nothing" : "the control: it builds outside");
            if (inside)
                Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.EqualTo(ToServer(held)), "and kept the item");
        });
    }

    /// <summary>
    ///     What the no-build gate for cable and spawn-on-click placers is subscribed on: every one of them is a stack, or
    ///         the gate does not see it.
    /// </summary>
    [Test]
    public void EveryServerPlacerIsAStack()
    {
        var factory = Server.ResolveDependency<IComponentFactory>();
        var protoMan = Server.ResolveDependency<IPrototypeManager>();

        var notStacks = protoMan.EnumeratePrototypes<EntityPrototype>()
            .Where(prototype => !prototype.Abstract &&
                                (prototype.TryGetComponent<CablePlacerComponent>(out _, factory) ||
                                 prototype.TryGetComponent<SpawnAfterInteractComponent>(out _, factory)) &&
                                !prototype.TryGetComponent<StackComponent>(out _, factory))
            .Select(prototype => prototype.ID)
            .ToList();

        Assert.That(notStacks, Is.Empty, "placers that are not stacks, which KsCrewVehicleNoBuildServerSystem does not cover");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DeployingABarrier(bool inside)
    {
        await PlaceAsync(inside);
        await SpawnTarget(Barrier);

        var locked = false;
        await Server.WaitPost(() => locked = SEntMan.System<LockSystem>().TryLock(STarget!.Value, SPlayer, skipDoAfter: true));
        await RunTicks(5);

        Assert.That(locked, Is.EqualTo(!inside), "locking is what deploys it");
        AssertAnchored(!inside);
    }
}
