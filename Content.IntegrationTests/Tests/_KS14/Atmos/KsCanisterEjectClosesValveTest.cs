#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Atmos.Piping.Unary.Systems;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     Taking the holding tank out of a canister closes its release valve, whichever way the tank comes out.
/// </summary>
[TestOf(typeof(SharedGasCanisterSystem))]
public sealed class KsCanisterEjectClosesValveTest : GameTest
{
    private static readonly EntProtoId CanisterPrototype = "OxygenCanister";
    private static readonly EntProtoId TankPrototype = "OxygenTank";
    private static readonly EntProtoId MobPrototype = "MobHuman";

    private (EntityUid Canister, EntityUid Tank, EntityUid Mob) Setup(MapCoordinates coordinates)
    {
        var entMan = Pair.Server.EntMan;
        var canister = entMan.SpawnEntity(CanisterPrototype, coordinates);
        var tank = entMan.SpawnEntity(TankPrototype, coordinates);
        var mob = entMan.SpawnEntity(MobPrototype, coordinates);
        var component = entMan.GetComponent<GasCanisterComponent>(canister);

        Assert.That(Pair.Server.System<ItemSlotsSystem>().TryInsert(canister, component.GasTankSlot, tank, null), "Tank did not insert.");
        var open = new GasCanisterChangeReleaseValveMessage(true) { Actor = mob };
        entMan.EventBus.RaiseLocalEvent(canister, open, broadcast: false);
        Assert.That(component.ReleaseValveOpen, Is.True, "precondition: the release valve opened through its message");
        return (canister, tank, mob);
    }

    [Test]
    public async Task EjectFromUiClosesValve()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var (canister, tank, mob) = Setup(map.MapCoords);
            var component = server.EntMan.GetComponent<GasCanisterComponent>(canister);
            Assert.That(component.ReleaseValveOpen, Is.True, "precondition: the valve is open before ejection");

            var message = new GasCanisterHoldingTankEjectMessage { Actor = mob };
            server.EntMan.EventBus.RaiseLocalEvent(canister, message, broadcast: false);

            Assert.That(component.GasTankSlot.HasItem, Is.False, "The tank was not ejected.");
            Assert.That(component.ReleaseValveOpen, Is.False, "The valve stayed open after the tank was ejected.");
        });
    }

    [Test]
    public async Task EjectByAnyOtherRouteClosesValve()
    {
        var server = Pair.Server;
        var canisterUid = EntityUid.Invalid;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var (canister, tank, _) = Setup(map.MapCoords);
            var component = server.EntMan.GetComponent<GasCanisterComponent>(canister);
            Assert.That(component.ReleaseValveOpen, Is.True, "precondition: the valve is open before ejection");

            Assert.That(server.System<ItemSlotsSystem>().TryEject(canister, component.GasTankSlot, null, out _), "Tank did not eject.");
            Assert.That(component.ReleaseValveOpen, Is.False, "The valve stayed open after the tank was ejected.");
            canisterUid = canister;
        });

        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var clientCanister = CEntMan.GetEntity(SEntMan.GetNetEntity(canisterUid));
            Assert.That(CEntMan.GetComponent<GasCanisterComponent>(clientCanister).ReleaseValveOpen, Is.False,
                "The client still sees the valve open after the tank was ejected.");
        });
    }
}
