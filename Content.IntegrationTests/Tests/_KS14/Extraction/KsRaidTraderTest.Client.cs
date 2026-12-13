#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A sale through the player's own client, where the item leaves the hand before the server hears of the click.
/// </summary>
public sealed partial class KsRaidTraderTest
{
    /// <summary>
    ///     A sale through the player's own client: the item leaves their hand there before the server hears of the
    ///         click, from the networked stamp and rate; the server then pays once, by the same numbers.
    /// </summary>
    [Test]
    public async Task ClientPredictsTheSale()
    {
        await SetUpWorld();
        EntityUid hatchUid = default;
        EntityUid lootUid = default;
        var expectedSale = 0;

        await Server.WaitAssertion(() =>
        {
            hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);
            lootUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            StartRaid();
            expectedSale = (int) Math.Floor(Price(lootUid) * SellRate);
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _a1);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_a1, lootUid), "precondition: held");
        });
        await Pair.RunTicksSync(10);

        var clientLootUid = Pair.ToClientUid(lootUid);
        var clientHatchUid = Pair.ToClientUid(hatchUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<KsRaidSellPointComponent>(clientHatchUid).SellRate, Is.EqualTo(SellRate),
                "the client's hatch should pay the ledger's rate");
            Assert.That(CEntMan.HasComponent<KsRaidLootComponent>(clientLootUid), "the client should know the item is loot");
            Assert.That(Client.System<SharedHandsSystem>().IsHolding(Pair.ToClientUid(_a1), clientLootUid), "precondition: the client sees it held");
        });

        await ClientUse(hatchUid);
        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<SharedHandsSystem>().IsHolding(Pair.ToClientUid(_a1), clientLootUid), Is.False,
                "the client should predict the sold item leaving the hand");
            Assert.That(CEntMan.IsQueuedForDeletion(clientLootUid), "the client should predict the sold item going");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), Is.False, "precondition: the server has not ticked since the click, so what the client shows is its own");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "precondition: nothing paid yet");
        });

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), "the server should take the sold item");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "the server should pay once, by the stamp");
        });
    }

    /// <summary>
    ///     A use of <paramref name="targetUid"/> with what the player holds, through the client's input system as a
    ///         click goes.
    /// </summary>
    private async Task ClientUse(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<Robust.Client.Input.IInputManager>();
                var function = EngineKeyFunctions.Use;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = Pair.ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
