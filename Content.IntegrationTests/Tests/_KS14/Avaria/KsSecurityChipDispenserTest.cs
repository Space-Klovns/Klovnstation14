#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Avaria;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsSecurityChipDispenserTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task SecurityStoreSpendsItsLimitedBudget()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var console = SEntMan.SpawnEntity("KsComputerSecurityChipDispenser", map.GridCoords);
            var buyer = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            var store = SEntMan.GetComponent<StoreComponent>(console);
            var initial = store.Balance["KsAvariaSecurityCoin"];
            var message = new StoreBuyListingMessage("KsAvariaSecurityAccessChip", null)
            {
                UiKey = StoreUiKey.Key,
                Actor = buyer,
            };
            SEntMan.EventBus.RaiseLocalEvent(console, message);
            Assert.That(store.Balance["KsAvariaSecurityCoin"], Is.LessThan(initial));
            Assert.That(SEntMan.System<SharedHandsSystem>().EnumerateHeld(buyer).Any(item => SEntMan.HasComponent<KsAccessChipComponent>(item)),
                "A purchase should give the buyer an access chip.");
            var price = initial - store.Balance["KsAvariaSecurityCoin"];
            for (var i = 0; i < 100 && store.Balance["KsAvariaSecurityCoin"] >= price; i++)
                SEntMan.EventBus.RaiseLocalEvent(console, message);
            var remaining = store.Balance["KsAvariaSecurityCoin"];
            Assert.That(remaining, Is.LessThan(price), "The starting budget should run out.");
            SEntMan.EventBus.RaiseLocalEvent(console, message);
            Assert.That(store.Balance["KsAvariaSecurityCoin"], Is.EqualTo(remaining));
        });
    }
}
