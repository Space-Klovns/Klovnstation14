#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Shared.Inventory;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     Live armband loadouts end up attached to the jumpsuit, whichever is applied first.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedAccessorySystem))]
public sealed class KsAccessoryLoadoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<LoadoutPrototype> ArmbandLoadout = "ClothingNeckArmbandSecurity";
    private static readonly EntProtoId Jumpsuit = "ClothingUniformJumpsuitColorGrey";
    private static readonly EntProtoId Human = "MobHuman";

    [TestCase(true)]
    [TestCase(false)]
    public async Task LoadoutArmbandIsAttachedToTheJumpsuit(bool jumpsuitFirst)
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        await Server.WaitAssertion(() =>
        {
            var spawning = SEntMan.System<SharedStationSpawningSystem>();
            var inventory = SEntMan.System<InventorySystem>();
            var accessories = SEntMan.System<KsSharedAccessorySystem>();
            var loadout = Server.ProtoMan.Index(ArmbandLoadout);
            var mob = SEntMan.SpawnEntity(Human, coordinates);
            var uniform = SEntMan.SpawnEntity(Jumpsuit, coordinates);

            if (jumpsuitFirst)
                Assert.That(inventory.TryEquip(mob, uniform, "jumpsuit", silent: true, force: true));

            spawning.EquipStartingGear(mob, loadout, raiseEvent: false);

            if (!jumpsuitFirst)
            {
                Assert.That(accessories.GetAccessories(uniform), Is.Empty, "no jumpsuit yet");
                Assert.That(inventory.TryEquip(mob, uniform, "jumpsuit", silent: true, force: true));
                var ev = new StartingGearEquippedEvent(mob);
                SEntMan.EventBus.RaiseLocalEvent(mob, ref ev);
            }

            var attached = accessories.GetAccessories(uniform);
            Assert.That(attached, Has.Count.EqualTo(1), "armband attached");
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(attached.Single()).EntityPrototype?.ID,
                Is.EqualTo(loadout.KsAccessories.Single().Id));
            Assert.That(!SEntMan.TryGetComponent(mob, out KsPendingAccessoriesComponent? pending) || pending.LifeStage > ComponentLifeStage.Running, "nothing left pending");
            Assert.That(inventory.TryGetSlotEntity(mob, "neck", out _), Is.False, "neck untouched");
        });
    }
}
