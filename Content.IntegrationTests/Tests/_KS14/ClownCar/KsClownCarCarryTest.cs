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
using Content.Shared.Disposal.Components;
using Content.Shared;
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
///     Inserting a fireman-carried mob into the clown car through the virtual item's interaction hook.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
[TestOf(typeof(KsCarriedMobUsedOnTargetSystem))]
[TestOf(typeof(KsCarriedMobDisposalUnitInsertSystem))]
public sealed class KsClownCarCarryTest : KsClownCarTestBase
{
    private readonly EntProtoId _disposalUnit = "DisposalUnit";

    private async Task<EntityUid> SpawnDisposalUnitAsync(TestMapData map, Vector2 position, bool anchored)
    {
        EntityUid unit = default;
        await Server.WaitPost(() =>
        {
            unit = SEntMan.SpawnEntity(_disposalUnit, new EntityCoordinates(map.Grid, position));
            if (!anchored)
            {
                var xform = SEntMan.GetComponent<TransformComponent>(unit);
                SEntMan.System<SharedTransformSystem>().Unanchor(unit, xform);
            }
        });
        await RunTicksSync(2);
        return unit;
    }

    private bool InDisposalContainer(EntityUid unit, EntityUid mob)
    {
        return SEntMan.System<SharedContainerSystem>().TryGetContainer(unit, DisposalUnitComponent.ContainerId,
                   out var container) && container.Contains(mob);
    }

    private BeforeRangedInteractEvent ClickCarriedOn(EntityUid carrier, EntityUid virtualItem, EntityUid target)
    {
        var click = SEntMan.GetComponent<TransformComponent>(target).Coordinates;
        var before = new BeforeRangedInteractEvent(carrier, virtualItem, target, click, canReach: true);
        SEntMan.EventBus.RaiseLocalEvent(virtualItem, before);
        return before;
    }

    [Test]
    public async Task FiremanCarryClickThroughVirtualItemInsertsCarriedMob()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var (carrier, victim, virtualItem) = await LiftIntoCarryAsync(scene, new Vector2(1.5f, 0.5f), new Vector2(2.5f, 0.5f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsCarriedMobVirtualItemComponent>(virtualItem),
                "the carry's virtual item carries the fork's marker");

            // Make sure the clicked/active hand is the one holding the virtual item, as a player clicking the car does.
            var hands = SEntMan.System<SharedHandsSystem>();
            var hand = hands.EnumerateHands(carrier).First(candidate =>
                hands.TryGetHeldItem(carrier, candidate, out var held) && held == virtualItem);
            hands.SetActiveHand(carrier, hand);

            var interaction = SEntMan.System<SharedInteractionSystem>();
            var click = SEntMan.GetComponent<TransformComponent>(scene.Car).Coordinates;
            interaction.UserInteraction(carrier, click, scene.Car);
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, victim), "the carried mob is inserted into the car's container");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(victim), Is.True);
            Assert.That(scene.Comp.Occupants, Does.Contain(victim));
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), Is.False, "the carry ended");
            Assert.That(SEntMan.HasComponent<KsCarryingComponent>(carrier), Is.False);
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(victim).CanCollide, Is.False, "occupant is hidden");
            Assert.That(scene.Comp.Driver, Is.Null, "fireman-carry insertion never makes a driver");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(victim).IsDriver, Is.False,
                "the carried mob is inserted as a passenger");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "no vehicle operator");
        });
    }

    [Test]
    public async Task FiremanCarryDirectBeforeRangedInteractIsInterceptedByTheCar()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var (carrier, victim, virtualItem) = await LiftIntoCarryAsync(scene, new Vector2(1.5f, 0.5f), new Vector2(2.5f, 0.5f));

        await Server.WaitAssertion(() =>
        {
            var click = SEntMan.GetComponent<TransformComponent>(scene.Car).Coordinates;
            var before = new BeforeRangedInteractEvent(carrier, virtualItem, scene.Car, click, canReach: true);
            SEntMan.EventBus.RaiseLocalEvent(virtualItem, before);
            Assert.That(before.Handled, "the virtual item's BeforeRangedInteract is handled");
            Assert.That(InCarContainer(scene.Car, victim), "the car intercepted the click and took the carried mob");
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), Is.False, "the carry ended");
        });
    }

    [Test]
    public async Task FiremanCarryClickOnDisposalUnitInsertsImmediately()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var disposal = await SpawnDisposalUnitAsync(map, new Vector2(4.5f, 2.5f), anchored: true);
        var (carrier, victim, virtualItem) = await LiftIntoCarryAsync(scene, new Vector2(1.5f, 0.5f), new Vector2(2.5f, 0.5f));

        await Server.WaitAssertion(() =>
        {
            var before = ClickCarriedOn(carrier, virtualItem, disposal);
            Assert.That(before.Handled, "the virtual item still consumes the click");
            Assert.That(InDisposalContainer(disposal, victim), "the carried mob is immediately in the disposal container");
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), Is.False, "the carry ended");
            Assert.That(SEntMan.HasComponent<KsCarryingComponent>(carrier), Is.False, "the carrier is free");
            Assert.That(InCarContainer(scene.Car, victim), Is.False, "the mob was not sent to the car");
        });
    }

    [Test]
    public async Task UnanchoredDisposalUnitRefusesFiremanCarryInsertAndKeepsCarrying()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var disposal = await SpawnDisposalUnitAsync(map, new Vector2(4.5f, 2.5f), anchored: false);
        var (carrier, victim, virtualItem) = await LiftIntoCarryAsync(scene, new Vector2(1.5f, 0.5f), new Vector2(2.5f, 0.5f));

        await Server.WaitAssertion(() =>
        {
            var before = ClickCarriedOn(carrier, virtualItem, disposal);
            Assert.That(before.Handled, "the virtual item still consumes the refused click");
            Assert.That(InDisposalContainer(disposal, victim), Is.False, "an unanchored unit refuses the carried mob");
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), Is.True, "the victim is still carried");
            Assert.That(InCarContainer(scene.Car, victim), Is.False);
        });
    }

    [Test]
    public async Task FullCarRefusesFiremanCarryInsertAndKeepsCarrying()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        await FillCarToCapacityAsync(scene, _dummy);
        var capacity = scene.Comp.Capacity;

        var (carrier, victim, virtualItem) = await LiftIntoCarryAsync(scene, new Vector2(1.5f, 0.5f), new Vector2(2.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            var click = SEntMan.GetComponent<TransformComponent>(scene.Car).Coordinates;
            var before = new BeforeRangedInteractEvent(carrier, virtualItem, scene.Car, click, canReach: true);
            SEntMan.EventBus.RaiseLocalEvent(virtualItem, before);
            Assert.That(before.Handled, "the virtual item still swallows the click");
            Assert.That(InCarContainer(scene.Car, victim), Is.False, "a full car refuses the carried mob");
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), Is.True, "the victim is still carried");
            Assert.That(scene.Comp.Occupants.Count, Is.EqualTo(capacity));
        });
    }
}
