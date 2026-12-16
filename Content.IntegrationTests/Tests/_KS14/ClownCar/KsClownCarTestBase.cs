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
///     Shared scene setup and helpers for the clown car tests, with every tuning value read back from spawned components.
/// </summary>
public abstract class KsClownCarTestBase : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    protected readonly EntProtoId _mob = "KsClownCarTestMob";
    protected readonly EntProtoId _dummy = "KsClownCarTestDummy";
    protected readonly EntProtoId _car = "KsClownCarTestCar";
    protected readonly EntProtoId _liveCar = "KsClownCar";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsClownCarTestMob

- type: entity
  id: KsClownCarTestDummy
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.2
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: MobState
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: Eye
  - type: ActionsContainer

- type: entity
  parent: KsClownCar
  id: KsClownCarTestCar
  components:
  - type: KsClownCar
    capacity: 8
    entryDelay: 0.5
    crashStun: 2
    ejectRadius: 1
    resistCooldown: 0.5
    resistAmount: 2
    resistDecayPerSecond: 1
    resistThreshold: 4
";

    protected sealed record Scene(TestMapData Map, EntityUid Car, KsClownCarComponent Comp);

    protected async Task<TestMapData> CreateMapAsync()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -4; x <= 6; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    mapSystem.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
                }
            }

            var gravity = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravity);

            var moles = new float[Atmospherics.AdjustedNumberOfGases];
            moles[(int)Gas.Oxygen] = 21.824779f;
            moles[(int)Gas.Nitrogen] = 82.10312f;
            SEntMan.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, new GasMixture(moles, Atmospherics.T20C));
        });
        return map;
    }

    protected async Task<Scene> SpawnCarAsync(TestMapData map, EntProtoId? prototype = null, Vector2? position = null)
    {
        EntityUid car = default;
        await Server.WaitPost(() =>
            car = SEntMan.SpawnEntity(prototype ?? _car, new EntityCoordinates(map.Grid, position ?? new Vector2(0.5f, 0.5f))));
        await RunTicksSync(2);
        return new Scene(map, car, SEntMan.GetComponent<KsClownCarComponent>(car));
    }

    protected async Task<EntityUid> SpawnMobAsync(TestMapData map, Vector2 position, EntProtoId? prototype = null)
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(prototype ?? _mob, new EntityCoordinates(map.Grid, position));
            if (SEntMan.HasComponent<BarotraumaComponent>(mob))
                SEntMan.RemoveComponent<BarotraumaComponent>(mob);
        });
        await RunTicksSync(2);
        return mob;
    }

    protected bool InCarContainer(EntityUid car, EntityUid mob, KsClownCarComponent? component = null)
    {
        component ??= SEntMan.GetComponent<KsClownCarComponent>(car);
        return SEntMan.System<SharedContainerSystem>().TryGetContainer(car, component.ContainerId, out var container) &&
               container.Contains(mob);
    }

    protected bool HasAction(EntityUid holder, EntityUid action)
    {
        return SEntMan.System<SharedActionsSystem>().GetActions(holder).Any(owned => owned.Owner == action);
    }

    protected async Task<bool> StartSelfEntryAsync(Scene scene, EntityUid mob)
    {
        var handled = false;
        await Server.WaitPost(() =>
        {
            var ev = new DragDropTargetEvent(mob, mob);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref ev);
            handled = ev.Handled;
        });
        return handled;
    }

    protected async Task<int> EntryTicksAsync(Scene scene)
    {
        var ticks = (int)Math.Ceiling(scene.Comp.EntryDelay.TotalSeconds * SGameTiming.TickRate) + 5;
        await RunTicksSync(ticks);
        return ticks;
    }

    protected async Task EnterByDragAsync(Scene scene, EntityUid mob)
    {
        Assert.That(await StartSelfEntryAsync(scene, mob), "self drag-drop must start entry");
        await EntryTicksAsync(scene);
    }

    protected async Task<EntityUid> InsertOccupantAsync(Scene scene, Vector2 position)
    {
        var mob = await SpawnMobAsync(scene.Map, position);
        await Server.WaitPost(() => SEntMan.System<KsClownCarSystem>().ForceInsert((scene.Car, scene.Comp), mob));
        await RunTicksSync(2);
        return mob;
    }

    protected async Task FillCarToCapacityAsync(Scene scene, EntProtoId dummy)
    {
        var capacity = scene.Comp.Capacity;
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < capacity; i++)
            {
                var occupant = SEntMan.SpawnEntity(dummy, new EntityCoordinates(scene.Map.Grid, new Vector2(0.5f, 0.5f)));
                SEntMan.System<KsClownCarSystem>().ForceInsert((scene.Car, scene.Comp), occupant);
            }
        });
        await RunTicksSync(2);
        Assert.That(scene.Comp.Occupants.Count, Is.EqualTo(capacity), "precondition: the car is full");
    }

    protected async Task<(EntityUid Carrier, EntityUid Victim, EntityUid VirtualItem)> LiftIntoCarryAsync(
        Scene scene, Vector2 carrierPosition, Vector2 victimPosition)
    {
        var carrier = await SpawnMobAsync(scene.Map, carrierPosition);
        var victim = await SpawnMobAsync(scene.Map, victimPosition);
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedStunSystem>().TryKnockdown(victim, TimeSpan.FromSeconds(60), refresh: true, autoStand: false);
            Assert.That(SEntMan.System<KsFiremanCarrySystem>().TryStartCarry(carrier, victim), "precondition: carry starts");
        });
        var carryTime = SEntMan.GetComponent<KsFiremanCarrierComponent>(carrier).CarryTime;
        await RunTicksSync((int)Math.Ceiling(carryTime.TotalSeconds * SGameTiming.TickRate) + 5);

        EntityUid virtualItem = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsBeingCarriedComponent>(victim), "precondition: victim is being carried");
            virtualItem = SEntMan.System<SharedHandsSystem>().EnumerateHeld(carrier).FirstOrDefault(held =>
                SEntMan.HasComponent<VirtualItemComponent>(held) &&
                SEntMan.GetComponent<VirtualItemComponent>(held).BlockingEntity == victim);
            Assert.That(virtualItem, Is.Not.EqualTo(EntityUid.Invalid), "the carry holds a virtual item for the victim");
        });
        return (carrier, victim, virtualItem);
    }

    protected async Task<(Scene Scene, EntityUid Driver, EntityUid Passenger)> SpawnDriverAndPassengerAsync(
        EntProtoId? carPrototype = null)
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, carPrototype);
        var driver = await InsertOccupantAsync(scene, new Vector2(2.5f, 0.5f));
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        Assert.That(scene.Comp.Driver, Is.EqualTo(driver), "precondition: separate driver");
        return (scene, driver, passenger);
    }
}
