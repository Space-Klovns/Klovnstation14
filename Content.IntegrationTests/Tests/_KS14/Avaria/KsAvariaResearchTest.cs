#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Lathe;
using Content.Server.Research.Systems;
using Content.Shared._KS14.Avaria;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Lathe;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Research.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaResearchTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestCase("KsAvariaAutolathe")]
    [TestCase("KsAvariaSecurityTechFab")]
    public async Task ChipGrantsAndRevokesOnlyWhileInserted(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var lathe = SEntMan.SpawnEntity(prototype, map.GridCoords);
            var other = SEntMan.SpawnEntity(prototype, map.GridCoords);
            var chip = SEntMan.SpawnEntity("KsSecurityAccessChip", map.GridCoords);
            var slots = SEntMan.System<ItemSlotsSystem>();
            var lathes = SEntMan.System<LatheSystem>();
            bool HasGun(EntityUid entity) => lathes.GetAvailableRecipes(entity, SEntMan.GetComponent<LatheComponent>(entity)).Any(id => id.ToString() == "KsAvariaWeaponPistolMk58");
            Assert.That(HasGun(lathe), Is.False);
            Assert.That(slots.TryInsert(lathe, "access_chip_1", chip, null), Is.True);
            Assert.That(HasGun(lathe), Is.True);
            Assert.That(HasGun(other), Is.False);
            Assert.That(slots.TryEject(lathe, "access_chip_1", null, out _), Is.True);
            Assert.That(HasGun(lathe), Is.False);
        });
    }

    [Test]
    public async Task CatalogueChargesOnceAndDistributesRecipes()
    {
        var map = await Pair.CreateTestMap();
        EntityUid server = default, console = default, lathe = default;
        await Server.WaitAssertion(() =>
        {
            server = SEntMan.SpawnEntity("KsAvariaResearchServer", map.GridCoords);
            console = SEntMan.SpawnEntity("KsComputerResearchCatalogue", map.GridCoords);
            lathe = SEntMan.SpawnEntity("KsAvariaAutolathe", map.GridCoords);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var research = SEntMan.System<ResearchSystem>();
            research.RegisterClient(console, server);
            research.RegisterClient(lathe, server);
            research.KsSyncCatalogue(console);
            var tech = research.GetAvailableTechnologies(console).First(t => t.Cost > 0 && t.Cost <= 25000 && t.RecipeUnlocks.Count > 0);
            var initial = SEntMan.GetComponent<ResearchServerComponent>(server).Points;
            var message = new KsResearchPurchaseMessage(tech.ID) { UiKey = KsResearchCatalogueUiKey.Key, Actor = console };
            SEntMan.EventBus.RaiseLocalEvent(console, message);
            Assert.That(SEntMan.GetComponent<ResearchServerComponent>(server).Points, Is.EqualTo(initial - tech.Cost));
            Assert.That(SEntMan.GetComponent<TechnologyDatabaseComponent>(server).UnlockedTechnologies, Does.Contain(new ProtoId<Content.Shared.Research.Prototypes.TechnologyPrototype>(tech.ID)));
            foreach (var recipe in tech.RecipeUnlocks)
                Assert.That(SEntMan.GetComponent<TechnologyDatabaseComponent>(lathe).UnlockedRecipes, Does.Contain(recipe));
            SEntMan.EventBus.RaiseLocalEvent(console, message);
            Assert.That(SEntMan.GetComponent<ResearchServerComponent>(server).Points, Is.EqualTo(initial - tech.Cost));
        });
    }
    [Test]
    public async Task SwitchingServersDoesNotGrantResearchToOldServer()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var first = SEntMan.SpawnEntity("KsAvariaResearchServer", map.GridCoords);
            var second = SEntMan.SpawnEntity("KsAvariaResearchServer", map.GridCoords);
            var console = SEntMan.SpawnEntity("KsComputerResearchCatalogue", map.GridCoords);
            var research = SEntMan.System<ResearchSystem>();
            research.UnregisterClient(console);
            research.RegisterClient(console, first);
            research.KsSyncCatalogue(console);
            var tech = research.GetAvailableTechnologies(console).First();
            research.AddTechnology(second, tech);
            research.UnregisterClient(console);
            research.RegisterClient(console, second);
            Assert.That(SEntMan.GetComponent<TechnologyDatabaseComponent>(first).UnlockedTechnologies,
                Does.Not.Contain(new ProtoId<Content.Shared.Research.Prototypes.TechnologyPrototype>(tech.ID)));
        });
    }

}
