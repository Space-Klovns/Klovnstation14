#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Shared setup for connected-pair clown car tests: a player-attached world with a test car prototype.
/// </summary>
public abstract class KsClownCarConnectedTestBase : MovementTest
{
    protected readonly EntProtoId Car = "KsClownCarConnectedTestCar";
    protected readonly EntProtoId Mob = "KsClownCarConnectedTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsClownCarConnectedTestMob

- type: entity
  parent: KsClownCar
  id: KsClownCarConnectedTestCar
  components:
  - type: KsClownCar
    capacity: 8
    entryDelay: 0.5
    requiredClownAttire: 0
    resistCooldown: 0.5
    resistAmount: 2
    resistDecayPerSecond: 1
    resistThreshold: 60
";

    protected EntityCoordinates Origin => SEntMan.GetCoordinates(PlayerCoords);

    protected EntityUid SpawnMob(EntityCoordinates coordinates)
    {
        return SEntMan.SpawnEntity(Mob, coordinates);
    }

    protected bool InCarContainer(EntityUid car, EntityUid mob)
    {
        var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
        return SEntMan.System<SharedContainerSystem>().TryGetContainer(car, comp.ContainerId, out var container) &&
               container.Contains(mob);
    }

    protected bool ClientContainerContains(EntityUid clientCar, EntityUid clientMob)
    {
        var comp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
        return CEntMan.System<SharedContainerSystem>().TryGetContainer(clientCar, comp.ContainerId, out var container) &&
               container.Contains(clientMob);
    }

    protected bool ClientInCarContainer(EntityUid serverCar, EntityUid serverMob)
    {
        return ClientContainerContains(ToClient(serverCar), ToClient(serverMob));
    }

    protected async Task<EntityUid> SpawnCarWithMobsAsync(Vector2 offset, params EntityUid[] occupants)
    {
        EntityUid car = default;
        await Server.WaitPost(() =>
        {
            car = SEntMan.SpawnEntity(Car, Origin.Offset(offset));
            var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
            var system = SEntMan.System<KsClownCarSystem>();
            foreach (var occupant in occupants)
                system.ForceInsert((car, comp), occupant);
        });
        await RunTicks(5);
        return car;
    }

    protected async Task EnterAsDriverAsync(EntityUid car, EntityUid mob)
    {
        var comp = SEntMan.GetComponent<KsClownCarComponent>(car);
        var started = false;
        await Server.WaitPost(() =>
            started = SEntMan.System<KsClownCarSystem>().TryStartEnter((car, comp), mob, mob));
        Assert.That(started, "precondition: self-entry starts");
        var ticks = (int)Math.Ceiling(comp.EntryDelay.TotalSeconds * STiming.TickRate) + 5;
        await RunTicks(ticks);
        await Server.WaitAssertion(() =>
            Assert.That(comp.Driver, Is.EqualTo(mob), "precondition: self-entry made the driver"));
    }

    protected async Task<int> SetPredictTickBiasAsync(int ticks)
    {
        var oldValue = 0;
        await Client.WaitPost(() =>
        {
            oldValue = Client.CfgMan.GetCVar(CVars.NetPredictTickBias);
            Client.CfgMan.SetCVar(CVars.NetPredictTickBias, ticks);
        });
        await RunTicks((int)STiming.TickRate);
        return oldValue;
    }

    protected async Task RestorePredictTickBiasAsync(int value)
    {
        await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredictTickBias, value));
    }
}
