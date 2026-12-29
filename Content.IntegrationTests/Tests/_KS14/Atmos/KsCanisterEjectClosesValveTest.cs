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
    public async Task EjectClosesValve()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();
        var canisters = new (EntityUid Uid, string Route)[2];

        EntityUid uiCanister = default, slotCanister = default, mob = default;
        await server.WaitAssertion(() =>
        {
            (uiCanister, _, mob) = Setup(map.MapCoords);
            (slotCanister, _, _) = Setup(map.MapCoords);
        });
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            foreach (var canisterUid in new[] { uiCanister, slotCanister })
                Assert.That(CEntMan.GetComponent<GasCanisterComponent>(Pair.ToClientUid(canisterUid)).ReleaseValveOpen, Is.True, "precondition: the client sees the valve open");
        });

        await server.WaitAssertion(() =>
        {
            server.EntMan.EventBus.RaiseLocalEvent(uiCanister, new GasCanisterHoldingTankEjectMessage { Actor = mob }, broadcast: false);
            canisters[0] = (uiCanister, "from the window");

            var slot = server.EntMan.GetComponent<GasCanisterComponent>(slotCanister).GasTankSlot;
            Assert.That(server.System<ItemSlotsSystem>().TryEject(slotCanister, slot, null, out _), "Tank did not eject.");
            canisters[1] = (slotCanister, "from its slot");

            foreach (var (canisterUid, route) in canisters)
            {
                var component = server.EntMan.GetComponent<GasCanisterComponent>(canisterUid);
                Assert.That(component.GasTankSlot.HasItem, Is.False, $"The tank was not ejected {route}.");
                Assert.That(component.ReleaseValveOpen, Is.False, $"The valve stayed open after the tank was ejected {route}.");
            }
        });

        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            foreach (var (canisterUid, route) in canisters)
            {
                Assert.That(CEntMan.GetComponent<GasCanisterComponent>(Pair.ToClientUid(canisterUid)).ReleaseValveOpen, Is.False,
                    $"The client still sees the valve open after the tank was ejected {route}.");
            }
        });
    }
}
