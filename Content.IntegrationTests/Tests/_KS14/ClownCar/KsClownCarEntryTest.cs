#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Gravity;
using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Resist;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Atmos;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car's occupancy, driver succession, capacity and deletion, against test prototypes with component-derived tuning.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
[TestOf(typeof(KsCarriedMobUsedOnTargetSystem))]
public sealed class KsClownCarEntryTest : KsClownCarTestBase
{
    [Test]
    public async Task SelfEntryMakesFirstEntrantDriverAndSecondPassenger()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        var passenger = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        Assert.That(scene.Comp.Capacity, Is.GreaterThanOrEqualTo(2), "precondition: room for a driver and passenger");

        await AssertCanDropAsync(scene, driver, passenger);
        await StartEntryAndAssertDoAfterAsync(scene, driver);
        await EntryTicksAsync(scene);
        var action = scene.Comp.ExitActionEntity!.Value;
        await AssertDriverStateAsync(scene, driver, action);

        await EnterByDragAsync(scene, passenger);
        await AssertPassengerStateAsync(scene, driver, passenger, action);
    }

    private async Task AssertCanDropAsync(Scene scene, EntityUid driver, EntityUid passenger)
    {
        await Server.WaitAssertion(() =>
        {
            var self = new CanDropTargetEvent(driver, driver);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref self);
            Assert.That(self.Handled, "self drag-drop is offered");
            Assert.That(self.CanDrop, "dragging yourself onto the car can enter");

            var other = new CanDropTargetEvent(driver, passenger);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref other);
            Assert.That(other.Handled);
            Assert.That(other.CanDrop, Is.False, "only self-entry is allowed by drag-drop");
        });
    }

    private async Task StartEntryAndAssertDoAfterAsync(Scene scene, EntityUid mob)
    {
        var handled = await StartSelfEntryAsync(scene, mob);
        Assert.That(handled, "self drag-drop starts entry");
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(mob), "entry takes a do-after");
            Assert.That(InCarContainer(scene.Car, mob), Is.False, "not inside yet");
        });
    }

    private async Task AssertDriverStateAsync(Scene scene, EntityUid driver, EntityUid action)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, driver), "first entrant is in the car's container");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { driver }), "occupant list in entry order");
            Assert.That(scene.Comp.Driver, Is.EqualTo(driver), "first entrant becomes the driver");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.EqualTo(driver),
                "the vehicle operator is the driver");
            var occupant = SEntMan.GetComponent<KsClownCarOccupantComponent>(driver);
            Assert.That(occupant.Car, Is.EqualTo(scene.Car));
            Assert.That(occupant.IsDriver, Is.True);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(driver).CanCollide, Is.False, "hidden occupant doesn't collide");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(driver), Is.True, "the driver's keys are relayed");
            Assert.That(HasAction(driver, action), "the driver gets the exit action");
        });
    }

    private async Task AssertPassengerStateAsync(Scene scene, EntityUid driver, EntityUid passenger, EntityUid action)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, passenger), "second entrant is in the container too");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { driver, passenger }), "entry order preserved");
            Assert.That(scene.Comp.Driver, Is.EqualTo(driver), "the first entrant stays driver");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.EqualTo(driver));
            var occupant = SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger);
            Assert.That(occupant.Car, Is.EqualTo(scene.Car));
            Assert.That(occupant.IsDriver, Is.False);
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(passenger), Is.False, "passengers cannot move");
            Assert.That(HasAction(passenger, action), Is.False, "passengers never get the exit action");
        });
    }
    [Test]
    public async Task SelfEntryDriverlessCarRequiresClownAttire()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _attireCar);
        var bare = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            var canDrop = new CanDropTargetEvent(bare, bare);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref canDrop);
            Assert.That(canDrop.Handled && canDrop.CanDrop,
                "the drop is offered so the refusal popup can explain the attire requirement");
        });
        Assert.That(await StartSelfEntryAsync(scene, bare), Is.False,
            "an unattired mob does not start self-entry into a driverless car");
        await EntryTicksAsync(scene);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants, Is.Empty);
            Assert.That(scene.Comp.Driver, Is.Null);
        });

        var attired = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        await Server.WaitPost(() => KsClownCarTestAttire.Equip(SEntMan, attired, scene.Comp.RequiredClownAttire));
        await EnterByDragAsync(scene, attired);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.EqualTo(attired), "an attired mob can become the driver");
        });

        await EnterByDragAsync(scene, bare);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.EqualTo(attired), "the attired driver stays driver");
            Assert.That(InCarContainer(scene.Car, bare), "an unattired mob may board as a passenger");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(bare).IsDriver, Is.False);
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { attired, bare }));
        });
    }

    [Test]
    public async Task SelfEntryRejectsClownTagsInMismatchedSlots()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _attireCar);
        var mob = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await Server.WaitPost(() => KsClownCarTestAttire.EquipMismatched(SEntMan, mob));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsClownCarSystem>().HasClownAttire((scene.Car, scene.Comp), mob), Is.False,
                "a clown tag only counts in its matching attire slot");
        });
        Assert.That(await StartSelfEntryAsync(scene, mob), Is.False,
            "a mob with mismatched attire tags cannot become the driver");
        await EntryTicksAsync(scene);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants, Is.Empty);
            Assert.That(scene.Comp.Driver, Is.Null);
        });
    }

    [Test]
    public async Task ForceInsertIntoDriverlessCarStaysPassenger()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var forced = await InsertOccupantAsync(scene, new Vector2(2.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { forced }));
            Assert.That(InCarContainer(scene.Car, forced), "the forced mob is in the container");
            Assert.That(scene.Comp.Driver, Is.Null, "ForceInsert never makes a driver");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "no vehicle operator");
            var occupant = SEntMan.GetComponent<KsClownCarOccupantComponent>(forced);
            Assert.That(occupant.IsDriver, Is.False, "the forced mob is a passenger");
            Assert.That(HasAction(forced, scene.Comp.ExitActionEntity!.Value), Is.False, "passengers get no exit action");
        });

        var next = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        await EnterByDragAsync(scene, next);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.EqualTo(next), "self-entry becomes driver of a driverless car");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(forced).IsDriver, Is.False,
                "the forced mob stays a passenger");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { forced, next }), "entry order preserved");
        });
    }

    [Test]
    public async Task DragDropEntryDoAfterCancelsOnMove()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var mob = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));

        Assert.That(await StartSelfEntryAsync(scene, mob), "entry starts");
        await RunTicksSync(2);
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(mob), "precondition: do-after running");
            SEntMan.System<SharedTransformSystem>().SetCoordinates(mob, new EntityCoordinates(scene.Map.Grid, new Vector2(5.5f, 2.5f)));
        });
        await RunTicksSync((int)Math.Ceiling(scene.Comp.EntryDelay.TotalSeconds * SGameTiming.TickRate) + 5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, mob), Is.False, "moving cancels entry");
            Assert.That(scene.Comp.Occupants, Is.Empty);
            Assert.That(scene.Comp.Driver, Is.Null);
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False);
        });
    }

    [Test]
    public async Task DriverExitLeavesCarDriverlessAndNextEntrantBecomesDriver()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        var passenger = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        await EnterByDragAsync(scene, driver);
        await EnterByDragAsync(scene, passenger);

        var action = scene.Comp.ExitActionEntity!.Value;
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasAction(driver, action), "precondition: driver has the action");
            Assert.That(HasAction(passenger, action), Is.False, "a passenger has no exit action");

            // A passenger cannot use the driver action: even if they try to raise it, nothing happens.
            var refused = new KsClownCarExitActionEvent { Performer = passenger };
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, (object) refused);
            Assert.That(InCarContainer(scene.Car, passenger), "a passenger stays in the car");

            SEntMan.System<SharedActionsSystem>().PerformAction(driver, (action, SEntMan.GetComponent<ActionComponent>(action)),
                predicted: false);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, driver), Is.False, "the driver leaves the car's container");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { passenger }), "only the passenger remains");
            Assert.That(scene.Comp.Driver, Is.Null, "the car becomes driverless");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "operator cleared");
            Assert.That(HasAction(driver, action), Is.False, "the action is taken back");
            Assert.That(HasAction(passenger, action), Is.False, "no promotion: the passenger gets no action");
            Assert.That(InCarContainer(scene.Car, passenger), "the passenger is not promoted or ejected");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger).IsDriver, Is.False);
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(driver), Is.False, "voluntary exit does not stun");
            Assert.That(SEntMan.HasComponent<StunnedComponent>(driver), Is.False);
        });

        // With occupants inside but no driver, the next entrant becomes driver.
        var next = await SpawnMobAsync(map, new Vector2(4.5f, 0.5f));
        await EnterByDragAsync(scene, next);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.EqualTo(next), "the next entrant becomes driver even with passengers present");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.EqualTo(next));
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { passenger, next }), "in entry order");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger).IsDriver, Is.False, "the old passenger stays passenger");
            Assert.That(HasAction(next, action), "the new driver gets the exit action");
            Assert.That(HasAction(passenger, action), Is.False);
        });
    }

    [Test]
    public async Task DriverDeathEjectsThemAndLeavesTheCarDriverless()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        var passenger = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        await EnterByDragAsync(scene, driver);
        await EnterByDragAsync(scene, passenger);

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(driver, MobState.Dead));
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(driver), Is.False, "a dead occupant is ejected");
            Assert.That(InCarContainer(scene.Car, driver), Is.False, "out of the container");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { passenger }), "removed from the occupant list");
            Assert.That(scene.Comp.Driver, Is.Null, "driver cleared, no promotion");
            Assert.That(InCarContainer(scene.Car, passenger), "remaining passenger stays inside");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null);
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(driver), Is.False, "death ejection is not a crash stun");
        });
    }

    [Test]
    public async Task FullCarRefusesSelfEntryAndForceInsert()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        // Fill the live prototype to its own capacity.
        await FillCarToCapacityAsync(scene, _dummy);
        var capacity = scene.Comp.Capacity;
        Assert.That(capacity, Is.GreaterThan(0), "precondition: positive capacity");

        var extra = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            var canDrop = new CanDropTargetEvent(extra, extra);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref canDrop);
            Assert.That(canDrop.Handled);
            Assert.That(canDrop.CanDrop,
                "a full car allows the self-drop attempt so TryStartEnter can show the full popup");

            var drag = new DragDropTargetEvent(extra, extra);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref drag);
            Assert.That(drag.Handled, Is.False, "no do-after is started when full");
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(extra), Is.False);
            Assert.That(SEntMan.System<KsClownCarSystem>().TryStartEnter((scene.Car, scene.Comp), extra, extra), Is.False);

            SEntMan.System<KsClownCarSystem>().ForceInsert((scene.Car, scene.Comp), extra);
            Assert.That(scene.Comp.Occupants.Count, Is.EqualTo(capacity), "force-insert refuses when full too");
            Assert.That(InCarContainer(scene.Car, extra), Is.False);
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(extra), Is.False);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.TryGetContainer(scene.Car, scene.Comp.ContainerId, out var container), Is.True);
            Assert.That(container!.ContainedEntities.Count, Is.EqualTo(capacity), "the full car's container is unchanged");
        });
    }

    [Test]
    public async Task CarDeletionEjectsEveryoneWithoutStun()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));

        await Server.WaitPost(() => SEntMan.DeleteEntity(scene.Car));
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            foreach (var uid in new[] { driver, passenger })
            {
                Assert.That(SEntMan.EntityExists(uid), "occupants survive the car's deletion");
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(uid), Is.False);
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(uid).CanCollide, Is.True);
                Assert.That(SEntMan.HasComponent<KnockedDownComponent>(uid), Is.False, "deletion ejection has no stun");
                Assert.That(SEntMan.HasComponent<StunnedComponent>(uid), Is.False);
            }
        });
    }
}
