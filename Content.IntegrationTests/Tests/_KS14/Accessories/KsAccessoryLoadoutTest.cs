#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Accessories;
using Content.Server.Clothing.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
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
[TestOf(typeof(KsAccessorySystem))]
public sealed class KsAccessoryLoadoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<LoadoutPrototype> ArmbandLoadout = "ClothingNeckArmbandSecurity";
    private static readonly EntProtoId Jumpsuit = "ClothingUniformJumpsuitColorGrey";
    private static readonly EntProtoId Human = "MobHuman";

    // The role loadout is applied before the job's own gear, which is where the jumpsuit comes from.
    [TestPrototypes]
    private const string Prototypes = @"
- type: playTimeTracker
  id: PlayTimeKsAccessoryLoadoutTester

- type: startingGear
  id: KsAccessoryLoadoutTesterGear
  equipment:
    jumpsuit: ClothingUniformJumpsuitColorGrey

- type: loadoutGroup
  id: KsAccessoryLoadoutTesterGroup
  name: generic-unknown
  loadouts:
  - ClothingNeckArmbandSecurity

- type: roleLoadout
  id: JobKsAccessoryLoadoutTester
  groups:
  - KsAccessoryLoadoutTesterGroup

- type: job
  id: KsAccessoryLoadoutTester
  playTimeTracker: PlayTimeKsAccessoryLoadoutTester
  startingGear: KsAccessoryLoadoutTesterGear

- type: playTimeTracker
  id: PlayTimeKsAccessoryOutfitTester

# The jumpsuit comes from the role loadout, after the armband.
- type: startingGear
  id: KsAccessoryOutfitTesterGear

- type: loadout
  id: KsAccessoryOutfitTesterJumpsuit
  equipment:
    jumpsuit: ClothingUniformJumpsuitColorGrey

- type: loadoutGroup
  id: KsAccessoryOutfitTesterJumpsuitGroup
  name: generic-unknown
  loadouts:
  - KsAccessoryOutfitTesterJumpsuit

- type: roleLoadout
  id: JobKsAccessoryOutfitTester
  groups:
  - KsAccessoryLoadoutTesterGroup
  - KsAccessoryOutfitTesterJumpsuitGroup

- type: job
  id: KsAccessoryOutfitTester
  playTimeTracker: PlayTimeKsAccessoryOutfitTester
  startingGear: KsAccessoryOutfitTesterGear
";

    private readonly ProtoId<LoadoutGroupPrototype> _loadoutGroup = "KsAccessoryLoadoutTesterGroup";
    private readonly ProtoId<Content.Shared.Roles.JobPrototype> _job = "KsAccessoryLoadoutTester";

    [Test]
    public async Task SpawnedJobAttachesTheSelectedArmbandToItsJumpsuit()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var loadout = new RoleLoadout("JobKsAccessoryLoadoutTester");
            loadout.SelectedLoadouts[_loadoutGroup] = new List<Loadout> { new() { Prototype = ArmbandLoadout } };
            var profile = new HumanoidCharacterProfile();
            profile.SetLoadout(loadout);

            var mob = SEntMan.System<StationSpawningSystem>().SpawnPlayerMob(testMap.GridCoords, _job, profile, station: null);

            Assert.That(SEntMan.System<InventorySystem>().TryGetSlotEntity(mob, "jumpsuit", out var uniform), "jumpsuit from the job gear");
            var attached = SEntMan.System<KsAccessorySystem>().GetAccessories(uniform!.Value);
            Assert.That(attached, Has.Count.EqualTo(1), "armband attached");
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(attached.Single()).EntityPrototype?.ID,
                Is.EqualTo(Server.ProtoMan.Index(ArmbandLoadout).KsAccessories.Single().Id));
            SEntMan.DeleteEntity(mob);
        });
    }

    [Test]
    public async Task OutfitAttachesTheLoadoutArmbandToItsJumpsuit()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            Assert.That(SEntMan.System<OutfitSystem>().SetOutfit(mob, "KsAccessoryOutfitTesterGear"));

            Assert.That(SEntMan.System<InventorySystem>().TryGetSlotEntity(mob, "jumpsuit", out var uniform), "jumpsuit from the role loadout");
            Assert.That(SEntMan.System<KsAccessorySystem>().GetAccessories(uniform!.Value), Has.Count.EqualTo(1), "armband attached");
            Assert.That(SEntMan.HasComponent<KsPendingAccessoriesComponent>(mob), Is.False, "nothing left pending");
            SEntMan.DeleteEntity(mob);
        });
    }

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
            var accessories = SEntMan.System<KsAccessorySystem>();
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
