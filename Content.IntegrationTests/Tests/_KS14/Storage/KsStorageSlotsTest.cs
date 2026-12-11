#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Storage;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Storage;

/// <summary>
///     A storage's shown slots take their items the way the storage does, and an item in one is used from the open
///         window like a stored item: clicked with an empty hand it comes out, clicked with a syringe it is drawn from.
///         The client raises the clicks predictively, as the window does.
/// </summary>
[TestFixture]
[TestOf(typeof(KsStorageSlotsSystem))]
public sealed class KsStorageSlotsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId RigPrototype = "ClothingBeltMilitaryWebbingMed";
    private static readonly EntProtoId JugPrototype = "Jug";

    private EntityUid _human;
    private EntityUid _rig;
    private EntityUid _jug;

    private async Task SetUp()
    {
        var map = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(map.Grid, 0.5f, 0.5f);

        await Server.WaitAssertion(() =>
        {
            _human = SEntMan.SpawnEntity("MobHuman", coordinates);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _human);
            _rig = SEntMan.SpawnEntity(RigPrototype, coordinates);
            _jug = SEntMan.SpawnEntity(JugPrototype, coordinates);

            var solutions = Server.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetDrainableSolution(_jug, out var jugSolution, out _), Is.True);
            Assert.That(solutions.TryAddReagent(jugSolution!.Value, "Water", FixedPoint2.New(50)), Is.True);

            // Inserted as a player does: the jug in hand, used on the rig.
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_human, _jug), Is.True);
            Server.System<SharedInteractionSystem>().InteractUsing(_human, _jug, _rig, SEntMan.GetComponent<TransformComponent>(_rig).Coordinates);
        });
        await Pair.RunTicksSync(5);
    }

    private bool InShownSlot()
    {
        var shown = SComp<KsStorageSlotsComponent>(_rig);
        return Server.System<KsStorageSlotsSystem>().TryGetShownSlot((_rig, shown), _jug, out _);
    }

    private FixedPoint2 SyringeWater(EntityUid syringe)
    {
        var injector = SComp<InjectorComponent>(syringe);
        return Server.System<SharedSolutionContainerSystem>().TryGetSolution(syringe, injector.SolutionName, out _, out var solution)
            ? solution.GetTotalPrototypeQuantity("Water")
            : FixedPoint2.Zero;
    }

    private async Task ClickJugInWindow()
    {
        await Client.WaitPost(() =>
            CEntMan.RaisePredictiveEvent(new KsStorageInteractWithSlotItemEvent(SEntMan.GetNetEntity(_rig), SEntMan.GetNetEntity(_jug))));
        await Pair.RunTicksSync(10);
    }

    private async Task SetWindowOpen(bool open)
    {
        await Server.WaitPost(() =>
        {
            var ui = Server.System<SharedUserInterfaceSystem>();
            if (open)
                ui.OpenUi(_rig, StorageComponent.StorageUiKey.Key, _human);
            else
                ui.CloseUi(_rig, StorageComponent.StorageUiKey.Key, _human);
        });
        await Pair.RunTicksSync(5);
    }

    [Test]
    public async Task InsertedJugGoesInAShownSlot()
    {
        await SetUp();
        await Server.WaitAssertion(() =>
        {
            Assert.That(InShownSlot(), Is.True, "A jug put into the rig must land in a jug slot.");
            Assert.That(SComp<StorageComponent>(_rig).Container.Contains(_jug), Is.False, "A slotted jug is not in the grid.");
        });
    }

    [Test]
    public async Task SyringeDrawsFromTheSlottedJug()
    {
        await SetUp();
        EntityUid syringe = default;
        await Server.WaitAssertion(() =>
        {
            syringe = SEntMan.SpawnEntity("Syringe", SEntMan.GetComponent<TransformComponent>(_human).Coordinates);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_human, syringe), Is.True);
        });
        await SetWindowOpen(true);

        await ClickJugInWindow();

        // Drawing from a container is a do-after; wait for it, however long the syringe's takes.
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        for (var i = 0; i < 10 * tickRate && SyringeWater(syringe) == FixedPoint2.Zero; i++)
        {
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SyringeWater(syringe), Is.GreaterThan(FixedPoint2.Zero),
                "Clicking the slotted jug with a syringe must draw from it.");
            Assert.That(InShownSlot(), Is.True, "Drawing from it leaves the jug in its slot.");
        });
    }

    [Test]
    public async Task EmptyHandTakesTheJugOnlyWhileOpen()
    {
        await SetUp();

        await ClickJugInWindow();
        await Server.WaitAssertion(() => Assert.That(InShownSlot(), Is.True, "With the window closed, a click must do nothing."));

        await SetWindowOpen(true);
        await ClickJugInWindow();
        await Server.WaitAssertion(() =>
        {
            Assert.That(InShownSlot(), Is.False);
            Assert.That(Server.System<SharedHandsSystem>().IsHolding(_human, _jug), Is.True, "An empty hand must take the jug.");
        });
    }

    [Test]
    public async Task SlottedJugIsReachedOnlyThroughTheOpenWindow()
    {
        await SetUp();

        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedInteractionSystem>().CanAccess(_human, _jug), Is.False,
                "With the window closed, a slotted jug is out of reach as a stored item is."));

        await SetWindowOpen(true);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedInteractionSystem>().CanAccess(_human, _jug), Is.True,
                "With the window open, a slotted jug is reached through it."));

        await SetWindowOpen(false);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedInteractionSystem>().CanAccess(_human, _jug), Is.False));
    }

    /// <summary>
    ///     The jug slots are added to upstream's rigs by partial prototypes: each must still be the upstream rig, with its
    ///         storage, as well as hold two jugs.
    /// </summary>
    [Test]
    public async Task RigsKeepTheirStorageAndGainTwoJugSlots(
        [Values("ClothingBeltMilitaryWebbingMed", "ClothingBeltMedical", "ClothingBeltMedicalFilled")] string rigId)
    {
        EntProtoId rigPrototype = rigId;
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var rig = SEntMan.SpawnEntity(rigPrototype, new EntityCoordinates(map.Grid, 0.5f, 0.5f));

            var shown = SComp<KsStorageSlotsComponent>(rig);
            Assert.That(shown.Slots, Has.Count.EqualTo(2));

            var slots = Server.System<ItemSlotsSystem>();
            foreach (var entry in shown.Slots)
            {
                Assert.That(slots.TryGetSlot(rig, entry.Slot, out var slot), Is.True, $"{entry.Slot} must be an item slot.");
                Assert.That(slot!.Whitelist, Is.Not.Null);
            }

            var storage = SComp<StorageComponent>(rig);
            Assert.That(storage.Grid, Is.Not.Empty, "The rig keeps its storage grid.");
        });
    }
}
