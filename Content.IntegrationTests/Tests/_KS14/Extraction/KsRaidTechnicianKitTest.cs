#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Lights;
using Content.Server._KS14.NPC.Repair;
using Content.Server.Cargo.Systems;
using Content.Server.Humanoid.Components;
using Content.Server.Light.EntitySystems;
using Content.Shared.Clothing.Components;
using Content.Shared.Electrocution;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the raid's technicians come in their own kit. Every one wears what its gear says (the vest, insulated
///         gloves), carries the gear's belt tools, and those tools are worth something, so a looted one scores and the
///         fence's hatch pays for it. Read off the live prototypes; the module's data is not static, so the YAML linter
///         does not demand it of public checkouts, and without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidTechnicianKitTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int MaxSpawns = 80;

    /// <summary>
    ///     A raid NT trooper and an elite, in the middle and the core zones.
    /// </summary>
    private readonly EntProtoId[] _lightCarrierSpawners =
    [
        "KsRaidSpawnerOperativeNtArmedPistol",
        "KsRaidSpawnerOperativeNtCorePistol",
        "KsRaidSpawnerOperativeNtArmedXL8",
        "KsRaidSpawnerOperativeNtCoreXL8",
    ];

    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly EntProtoId _cable = "CableHVStack10";
    private readonly EntProtoId _combatGloves = "ClothingHandsGlovesCombat";
    private readonly EntProtoId _technicianSpawner = "KsRaidSpawnerOperativeNtTechnician";

    private List<StartingGearPrototype> TechnicianGears()
    {
        var spawner = SProtoMan.Index(_technicianSpawner);
        Assert.That(spawner.TryGetComponent<RandomHumanoidSpawnerComponent>(out var spawnerComponent, SEntMan.ComponentFactory), Is.True);
        var settings = SProtoMan.Index(spawnerComponent!.SettingsPrototypeId!.Value);
        Assert.That(settings.Components, Is.Not.Null);
        Assert.That(settings.Components!.TryGetValue(SEntMan.ComponentFactory.GetComponentName<LoadoutComponent>(), out var entry), Is.True);
        var loadout = (LoadoutComponent) entry!.Component;
        return loadout.StartingGear!.Select(id => SProtoMan.Index(id)).Distinct().ToList();
    }

    /// <summary>
    ///     What the repair crew needs on the body: every technician carries the HV cable it mends a lead with in the vest, the
    ///         spawner's settings make it a repair crew member, and the seniors, who keep combat gloves on, carry a proper
    ///         insulated pair in the bag. Read off the gears' own storage lists, which the test below shows is what ends
    ///         up in the bag, with nothing spilled.
    /// </summary>
    private void AssertGearsCarryCableAndSeniorsAProperInsulatedPair(List<StartingGearPrototype> gears)
    {
        var spawner = SProtoMan.Index(_technicianSpawner);
        Assert.That(spawner.TryGetComponent<RandomHumanoidSpawnerComponent>(out var spawnerComponent, SEntMan.ComponentFactory), Is.True);
        var settings = SProtoMan.Index(spawnerComponent!.SettingsPrototypeId!.Value);
        Assert.That(settings.Components!.ContainsKey(SEntMan.ComponentFactory.GetComponentName<KsNpcRepairCrewComponent>()), Is.True,
            "the technicians are not repair crew");

        var seniors = 0;
        foreach (var gear in gears)
        {
            var cableId = SProtoMan.Index(_cable).ID;
            Assert.That(gear.Storage["outerClothing"].Select(id => id.Id), Does.Contain(cableId), $"{gear.ID}: no cable in the vest");

            var worn = SProtoMan.Index(gear.Equipment["gloves"]);
            if (worn.ID != _combatGloves.Id)
                continue;

            seniors++;
            var insulatedPair = gear.Storage["back"].Select(id => SProtoMan.Index(id)).Where(prototype =>
                prototype.TryGetComponent<InsulatedComponent>(out var insulatedComponent, SEntMan.ComponentFactory) &&
                insulatedComponent!.Coefficient == 0f).ToList();
            Assert.That(insulatedPair, Has.Count.EqualTo(1), $"{gear.ID}: the bag should hold exactly one proper insulated pair");
        }

        Assert.That(seniors, Is.GreaterThan(0), "no technician gear keeps combat gloves on");
    }

    /// <summary>
    ///     Each technician spawned has every slot its gear fills (the vest above all), insulated gloves, and the tools
    ///         of its gear's belt, none left on the floor; both kinds of gear come up; and each tool is priced.
    /// </summary>
    [Test]
    public async Task TestTechniciansWearTheirKitAndCarryPricedTools()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var gears = TechnicianGears();
        Assert.That(gears, Has.Count.GreaterThan(1), "the technicians have a single kit");
        await Server.WaitAssertion(() => AssertGearsCarryCableAndSeniorsAProperInsulatedPair(gears));

        var map = await Pair.CreateTestMap();
        var seenGears = new HashSet<string>();

        for (var round = 0; round < MaxSpawns && seenGears.Count < gears.Count; round++)
        {
            await Server.WaitPost(() => SEntMan.SpawnAtPosition(_technicianSpawner, map.GridCoords));
            await Pair.RunTicksSync(5);

            await Server.WaitAssertion(() =>
            {
                var inventorySystem = SEntMan.System<InventorySystem>();
                var pricingSystem = SEntMan.System<PricingSystem>();
                var query = SEntMan.AllEntityQueryEnumerator<InventoryComponent, TransformComponent>();
                var technicians = new List<EntityUid>();
                while (query.MoveNext(out var uid, out _, out var transformComponent))
                {
                    if (transformComponent.MapUid == map.MapUid)
                        technicians.Add(uid);
                }

                Assert.That(technicians, Has.Count.EqualTo(1), "one spawner, one technician");
                var technician = technicians[0];

                // Which gear it was given: the one whose gloves it wears.
                Assert.That(inventorySystem.TryGetSlotEntity(technician, "gloves", out var glovesUid), Is.True, "no gloves");
                var glovesId = SEntMan.GetComponent<MetaDataComponent>(glovesUid!.Value).EntityPrototype!.ID;
                var gear = gears.Single(candidate => candidate.Equipment["gloves"] == glovesId);
                seenGears.Add(gear.ID);

                Assert.That(SEntMan.HasComponent<InsulatedComponent>(glovesUid.Value), Is.True, $"{glovesId} do not insulate");

                AssertCarriesAWorkingLight(technician, gear.ID);

                foreach (var (slot, prototypeId) in gear.Equipment)
                {
                    Assert.That(inventorySystem.TryGetSlotEntity(technician, slot, out var worn), Is.True, $"{gear.ID}: nothing in {slot}");
                    Assert.That(SEntMan.GetComponent<MetaDataComponent>(worn!.Value).EntityPrototype!.ID, Is.EqualTo(prototypeId.Id), $"{gear.ID}: {slot}");
                }

                foreach (var (slot, packed) in gear.Storage)
                {
                    Assert.That(inventorySystem.TryGetSlotEntity(technician, slot, out var holderUid), Is.True);
                    var held = SEntMan.GetComponent<StorageComponent>(holderUid!.Value).Container.ContainedEntities
                        .Select(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID)
                        .Order().ToList();
                    Assert.That(held, Is.EqualTo(packed.Select(id => id.Id).Order().ToList()), $"{gear.ID}: what {slot} holds");

                    // Tools score and sell by their price, as the raid's loot stamp reads it.
                    if (slot != "belt")
                        continue;

                    foreach (var toolUid in SEntMan.GetComponent<StorageComponent>(holderUid.Value).Container.ContainedEntities)
                    {
                        Assert.That(pricingSystem.GetPrice(toolUid, includeContents: false), Is.GreaterThan(0),
                            $"{SEntMan.ToPrettyString(toolUid)} is worth nothing to the fence");
                    }
                }
            });

            await Server.WaitPost(() =>
            {
                var query = SEntMan.AllEntityQueryEnumerator<TransformComponent>();
                var doomed = new List<EntityUid>();
                while (query.MoveNext(out var uid, out var transformComponent))
                {
                    if (transformComponent.MapUid == map.MapUid && transformComponent.ParentUid == map.Grid.Owner)
                        doomed.Add(uid);
                }

                foreach (var uid in doomed)
                    SEntMan.DeleteEntity(uid);
            });
        }

        Assert.That(seenGears, Has.Count.EqualTo(gears.Count), $"in {MaxSpawns} technicians, only {string.Join(", ", seenGears)} came up");
    }

    /// <summary>
    ///     The mob carries a light in a worn slot, its <see cref="KsNpcFlashlightComponent"/> has found it, and the light
    ///         switches on (a cell in it, charged). Returns the light, switched off again.
    /// </summary>
    private EntityUid AssertCarriesAWorkingLight(EntityUid mob, string what)
    {
        Assert.That(SEntMan.TryGetComponent<KsNpcFlashlightComponent>(mob, out var flashlightComponent), Is.True, $"{what}: no KsNpcFlashlight");
        var lightUid = flashlightComponent!.LightUid;
        Assert.That(lightUid, Is.Not.Null, $"{what}: carries no light it has found");
        Assert.That(SEntMan.TryGetComponent<HandheldLightComponent>(lightUid!.Value, out var handheldLightComponent), Is.True, $"{what}: its light is no handheld light");

        var handheldLightSystem = SEntMan.System<HandheldLightSystem>();
        Assert.That(handheldLightSystem.TurnOn(mob, (lightUid.Value, handheldLightComponent!)), Is.True, $"{what}: its light does not switch on");
        Assert.That(handheldLightComponent!.Activated, Is.True, $"{what}: its light stays dark");
        handheldLightSystem.TurnOff((lightUid.Value, handheldLightComponent), makeNoise: false);
        return lightUid.Value;
    }

    /// <summary>
    ///     A raid NT trooper and an elite, in the middle and the core zones, each wear a light in a pocket and track it,
    ///         and a stock cell lights it for some minutes (24 for the seclite at the time of writing).
    /// </summary>
    [Test]
    public async Task TestTroopersAndElitesCarryAWorkingPocketLight()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        foreach (var spawnerId in _lightCarrierSpawners)
        {
            var map = await Pair.CreateTestMap();
            await Server.WaitPost(() => SEntMan.SpawnAtPosition(spawnerId, map.GridCoords));
            await Pair.RunTicksSync(5);

            await Server.WaitAssertion(() =>
            {
                var query = SEntMan.AllEntityQueryEnumerator<InventoryComponent, TransformComponent>();
                EntityUid mob = default;
                while (query.MoveNext(out var uid, out _, out var transformComponent))
                {
                    if (transformComponent.MapUid == map.MapUid)
                        mob = uid;
                }

                Assert.That(mob, Is.Not.EqualTo(EntityUid.Invalid), $"{spawnerId}: spawned nobody");
                var lightUid = AssertCarriesAWorkingLight(mob, spawnerId.Id);
                Assert.That(SEntMan.System<InventorySystem>().TryGetContainingSlot(lightUid, out var slot), Is.True, $"{spawnerId}: the light is in no slot");
                Assert.That(slot!.SlotFlags & SlotFlags.POCKET, Is.Not.EqualTo(SlotFlags.NONE), $"{spawnerId}: the light is not in a pocket");

                var handheldLightComponent = SEntMan.GetComponent<HandheldLightComponent>(lightUid);
                Assert.That(SEntMan.System<PowerCellSystem>().TryGetBatteryFromSlotOrEntity(lightUid, out var battery), Is.True, $"{spawnerId}: the light has no cell");
                var seconds = SEntMan.System<SharedBatterySystem>().GetCharge(battery!.Value.AsNullable()) / handheldLightComponent.Wattage;
                Assert.That(seconds, Is.GreaterThan(5 * 60), $"{spawnerId}: a stock cell lights {seconds / 60f:F1} minutes");
            });
        }
    }

    /// <summary>
    ///     A technician that dies leaves its kit (the vest, the belt and the tools in it) for whoever kills it, while a
    ///         regular NT trooper's worn gear is melted away with it: the technician has no death acidifier.
    /// </summary>
    [Test]
    public async Task TestDeadTechnicianLeavesItsKitAndDeadTrooperDoesNot()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var technicianKit = await KillAndCollectKit(_technicianSpawner);
        var trooperKit = await KillAndCollectKit(_trooperSpawner);

        Assert.Multiple(() =>
        {
            Assert.That(technicianKit, Is.Not.Empty);
            Assert.That(technicianKit.Select(item => item.Deleted), Has.All.False, "technician kit should be left behind: " + string.Join(", ", technicianKit));
            Assert.That(trooperKit, Is.Not.Empty);
            Assert.That(trooperKit.Select(item => item.Deleted), Has.All.True, "trooper worn gear should melt: " + string.Join(", ", trooperKit));
        });
    }

    private readonly EntProtoId _trooperSpawner = "KsRaidSpawnerOperativeNtArmedPistol";

    /// <summary>
    ///     Spawns the spawner's mob, kills it, and returns its worn and carried items (with what the belt holds) and
    ///         whether each was deleted after a few ticks.
    /// </summary>
    private async Task<List<(string Name, bool Deleted)>> KillAndCollectKit(EntProtoId spawner)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() => SEntMan.SpawnAtPosition(spawner, map.GridCoords));
        await Pair.RunTicksSync(5);

        var items = new List<EntityUid>();
        var names = new List<string>();
        await Server.WaitPost(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<InventoryComponent, TransformComponent>();
            EntityUid mob = default;
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == map.MapUid)
                    mob = uid;
            }

            Assert.That(mob, Is.Not.EqualTo(EntityUid.Invalid));
            var inventorySystem = SEntMan.System<InventorySystem>();
            var slotEnumerator = inventorySystem.GetSlotEnumerator(mob);
            while (slotEnumerator.NextItem(out var item))
            {
                // The gun is dropped as the mob falls, before an acidifier could take it: only what is worn counts (the slots, not the hands), with what its
                // storage holds (the belt's tools).
                items.Add(item);
                names.Add(SEntMan.ToPrettyString(item));
                if (!SEntMan.TryGetComponent<StorageComponent>(item, out var storageComponent))
                    continue;

                foreach (var contained in storageComponent.Container.ContainedEntities)
                {
                    items.Add(contained);
                    names.Add(SEntMan.ToPrettyString(contained));
                }
            }

            // Past the mob's own critical state: straight to dead.
            SEntMan.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead);
        });

        await Pair.RunTicksSync(10);
        var result = new List<(string Name, bool Deleted)>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < items.Count; i++)
            {
                result.Add((names[i], SEntMan.Deleted(items[i])));
            }
        });

        return result;
    }
}
