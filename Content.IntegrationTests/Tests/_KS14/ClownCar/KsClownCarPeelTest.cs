#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.DragDrop;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Slippery;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car's peel hopper container: initial stored peels, dropping one stored entity, and loading any
///         slippery item by interacting with the car.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarPeelTest : KsClownCarTestBase
{
    private static readonly EntProtoId BananaPeel = "TrashBananaPeel";
    private static readonly EntProtoId Soap = "Soap";
    private static readonly EntProtoId NonSlippery = "FoodBanana";

    [Test]
    public async Task LivePrototypeStartsWithFiveStoredPeelsAndDropAction()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var container = PeelContainer(scene);
            Assert.That(container.ContainedEntities, Has.Count.EqualTo(5),
                "the live car starts with five peels in its peels container");
            foreach (var stored in container.ContainedEntities)
            {
                var meta = SEntMan.GetComponent<MetaDataComponent>(stored);
                Assert.That(meta.EntityPrototype?.ID, Is.EqualTo(BananaPeel.Id),
                    "initial stored peels are TrashBananaPeel");
                Assert.That(SEntMan.HasComponent<SlipperyComponent>(stored), Is.True,
                    "stored peels are slippery items");
            }

            Assert.That(scene.Comp.DropPeelActionEntity, Is.Not.Null, "map init creates the drop-peel action entity");
            var actionEntity = scene.Comp.DropPeelActionEntity!.Value;
            Assert.That(SEntMan.HasComponent<ActionComponent>(actionEntity), "the drop-peel action entity is an action");
            var instant = SEntMan.GetComponent<InstantActionComponent>(actionEntity);
            Assert.That(instant.Event, Is.InstanceOf<KsClownCarDropPeelActionEvent>(),
                "the drop-peel action raises the peel drop event");

            var prototype = SProtoMan.Index(scene.Comp.DropPeelAction);
            Assert.That(prototype.TryComp<InstantActionComponent>(out var prototypeInstant, SEntMan.ComponentFactory),
                Is.True, "the drop-peel action prototype has an InstantAction");
            Assert.That(prototypeInstant!.Event, Is.InstanceOf<KsClownCarDropPeelActionEvent>());
        });
    }

    [Test]
    public async Task DriverDropsExistingStoredPeelsToCarCoordinatesUntilEmptyAndPassengerCannot()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        var action = scene.Comp.DropPeelActionEntity!.Value;

        await AssertActionsAssignedToDriverOnlyAsync(scene, driver, passenger, action);
        await AssertPassengerCannotDropAsync(scene, passenger);
        await DropAllStoredPeelsAsync(scene, driver, action);
        await AssertEmptyContainerRefusesDropAsync(scene, driver, action);
    }

    private async Task AssertActionsAssignedToDriverOnlyAsync(Scene scene, EntityUid driver, EntityUid passenger,
        EntityUid action)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasAction(driver, action), "the driver has the drop-peel action");
            Assert.That(HasAction(passenger, action), Is.False, "a passenger has no drop-peel action");
        });
    }

    private async Task AssertPassengerCannotDropAsync(Scene scene, EntityUid passenger)
    {
        await Server.WaitAssertion(() =>
        {
            var before = PeelContainer(scene).ContainedEntities.ToArray();
            var attempted = new KsClownCarDropPeelActionEvent { Performer = passenger };
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, (object) attempted);
            Assert.That(attempted.Handled, Is.False, "a passenger's drop-peel event is refused");
            Assert.That(PeelContainer(scene).ContainedEntities, Is.EqualTo(before),
                "a passenger cannot remove a stored peel");
        });
    }

    private async Task DropAllStoredPeelsAsync(Scene scene, EntityUid driver, EntityUid action)
    {
        var initialCount = 0;
        var slipperyCount = 0;
        await Server.WaitAssertion(() =>
        {
            initialCount = PeelContainer(scene).ContainedEntities.Count;
            slipperyCount = CountSlippery();
            Assert.That(initialCount, Is.GreaterThan(0), "precondition: the car holds stored peels");
        });

        for (var dropped = 0; dropped < initialCount; dropped++)
            await DropOnePeelAsync(scene, driver, action, initialCount - dropped - 1, slipperyCount);
    }

    private async Task DropOnePeelAsync(Scene scene, EntityUid driver, EntityUid action, int expectedRemaining,
        int slipperyCount)
    {
        EntityUid droppedPeel = default;
        await Server.WaitAssertion(() =>
        {
            var stored = PeelContainer(scene).ContainedEntities;
            Assert.That(stored.Count, Is.EqualTo(expectedRemaining + 1), "precondition: stored peel count");
            droppedPeel = stored[^1];
            SEntMan.System<SharedActionsSystem>().PerformAction(driver,
                (action, SEntMan.GetComponent<ActionComponent>(action)), predicted: false);
        });
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var container = PeelContainer(scene);
            Assert.That(container.ContainedEntities.Count, Is.EqualTo(expectedRemaining),
                "dropping removes one stored entity from the peels container");
            Assert.That(container.ContainedEntities, Does.Not.Contain(droppedPeel));
            Assert.That(SEntMan.EntityExists(droppedPeel), Is.True, "the stored peel itself is moved to the map");
            Assert.That(SEntMan.HasComponent<SlipperyComponent>(droppedPeel), Is.True);
            var transform = SEntMan.System<SharedTransformSystem>();
            var distance = (transform.GetWorldPosition(droppedPeel) - transform.GetWorldPosition(scene.Car)).Length();
            Assert.That(distance, Is.LessThan(0.05f), "the dropped peel lands at the car's coordinates");
            Assert.That(CountSlippery(), Is.EqualTo(slipperyCount),
                "dropping moves an existing peel without spawning a new entity");
        });
    }

    private async Task AssertEmptyContainerRefusesDropAsync(Scene scene, EntityUid driver, EntityUid action)
    {
        var slipperyBefore = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(PeelContainer(scene).ContainedEntities, Is.Empty, "precondition: the peels container is empty");
            slipperyBefore = CountSlippery();
            SEntMan.System<SharedActionsSystem>().PerformAction(driver,
                (action, SEntMan.GetComponent<ActionComponent>(action)), predicted: false);
        });
        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(PeelContainer(scene).ContainedEntities, Is.Empty, "the peels container stays empty");
            Assert.That(CountSlippery(), Is.EqualTo(slipperyBefore), "an empty hopper spawns no peel");
        });
    }

    [Test]
    public async Task InteractingHeldSlipperyItemsStoresSameEntityIncludingNonBanana()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var user = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));

        foreach (var prototype in new[] { BananaPeel, Soap })
            await AssertSlipperyItemLoadsAsync(scene, user, prototype);
        await AssertNonSlipperyItemRejectedAsync(scene, user);
    }

    private async Task AssertSlipperyItemLoadsAsync(Scene scene, EntityUid user, EntProtoId prototype)
    {
        EntityUid item = default;
        await Server.WaitPost(() =>
            item = SEntMan.SpawnEntity(prototype, new EntityCoordinates(scene.Map.Grid, new Vector2(2.5f, 0.5f))));
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SlipperyComponent>(item), Is.True,
                $"precondition: {prototype} is slippery");
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, item), Is.True, "precondition: the user holds the item");
            var countBefore = PeelContainer(scene).ContainedEntities.Count;

            var interaction = SEntMan.System<SharedInteractionSystem>();
            var carCoordinates = SEntMan.GetComponent<TransformComponent>(scene.Car).Coordinates;
            Assert.That(interaction.InteractUsing(user, item, scene.Car, carCoordinates), Is.True,
                "the item-on-car interaction handles loading the slippery item");

            var container = PeelContainer(scene);
            Assert.That(container.ContainedEntities, Does.Contain(item), "the exact same entity is stored");
            Assert.That(container.ContainedEntities.Count, Is.EqualTo(countBefore + 1), "the container gains one entity");
            Assert.That(SEntMan.EntityExists(item), Is.True, "loading stores the item instead of deleting it");
            Assert.That(hands.IsHolding(user, item), Is.False, "the loaded item leaves the user's hand");
            Assert.That(InCarContainer(scene.Car, user), Is.False, "loading does not enter the user");
        });
    }

    private async Task AssertNonSlipperyItemRejectedAsync(Scene scene, EntityUid user)
    {
        EntityUid item = default;
        await Server.WaitPost(() =>
            item = SEntMan.SpawnEntity(NonSlippery, new EntityCoordinates(scene.Map.Grid, new Vector2(2.5f, 0.5f))));
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SlipperyComponent>(item), Is.False,
                "precondition: the item is not slippery");
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, item), Is.True, "precondition: the user holds the item");
            var interaction = SEntMan.System<SharedInteractionSystem>();
            var carCoordinates = SEntMan.GetComponent<TransformComponent>(scene.Car).Coordinates;
            interaction.InteractUsing(user, item, scene.Car, carCoordinates);
            Assert.That(PeelContainer(scene).ContainedEntities, Does.Not.Contain(item),
                "a non-slippery item is not loadable");
            Assert.That(hands.IsHolding(user, item), Is.True, "the non-slippery item stays in hand");
            Assert.That(InCarContainer(scene.Car, user), Is.False);
        });
    }

    [Test]
    public async Task DragDroppingPeelOntoCarNoLongerLoads()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var user = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        EntityUid peel = default;
        await Server.WaitPost(() =>
            peel = SEntMan.SpawnEntity(BananaPeel, new EntityCoordinates(scene.Map.Grid, new Vector2(2.5f, 0.5f))));
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var countBefore = PeelContainer(scene).ContainedEntities.Count;
            var canDrop = new CanDropTargetEvent(user, peel);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref canDrop);
            Assert.That(canDrop.Handled, "the car still answers drop-target eligibility");
            Assert.That(canDrop.CanDrop, Is.False, "a dragged peel is no longer loadable by drag-drop");

            var drag = new DragDropTargetEvent(user, peel);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref drag);
            Assert.That(drag.Handled, Is.False, "dropping a peel onto the car is not handled");
            Assert.That(PeelContainer(scene).ContainedEntities.Count, Is.EqualTo(countBefore),
                "drag-drop leaves the peels container unchanged");
            Assert.That(PeelContainer(scene).ContainedEntities, Does.Not.Contain(peel));
            Assert.That(SEntMan.EntityExists(peel), Is.True, "the dragged peel is not consumed");
        });
    }

    private BaseContainer PeelContainer(Scene scene)
    {
        var containers = SEntMan.System<SharedContainerSystem>();
        Assert.That(containers.TryGetContainer(scene.Car, scene.Comp.PeelContainerId, out var container), Is.True,
            $"the car has the '{scene.Comp.PeelContainerId}' container");
        return container!;
    }

    private int CountSlippery()
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<SlipperyComponent>();
        while (query.MoveNext(out _, out _))
            count++;
        return count;
    }
}
