#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.EntitySystems;
using Content.Shared.Audio;
using Content.Shared.Emag.Components;
using Content.Shared.Emag.Systems;
using Content.Shared.Materials;
using Content.Shared.VendingMachines;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Audio;

/// <summary>
///     The recycler, vending machines and gas pumps get their sounds from partials and a small system; a partial that
///         stopped applying looks just like the unmodified prototype.
/// </summary>
[TestFixture]
public sealed class KsMachineSoundsTest : GameTest
{
    private const string GrindMaterials = "/Audio/_KS14/Machines/Recycler/grind_materials.ogg";
    private const string GrindPerson = "/Audio/_KS14/Machines/Recycler/grind_person.ogg";

    private static readonly EntProtoId[] Pumps =
    [
        "GasPressurePump", "GasVolumePump",
        "GasPressurePumpAlt1", "GasPressurePumpAlt2",
        "GasVolumePumpAlt1", "GasVolumePumpAlt2",
    ];

    private static readonly EntProtoId Recycler = "Recycler";
    private static readonly EntProtoId FloorVendor = "VendingMachineCondiments";
    private static readonly EntProtoId WallVendor = "VendingMachineWallMedicalCivilian";
    private static readonly EntProtoId Coffee = "VendingMachineCoffee";
    private static readonly ProtoId<SoundCollectionPrototype> VendingDispense = "KsVendingDispense";
    private readonly EntProtoId _reclaimer = "KsTestSoundReclaimer";
    private readonly EntProtoId _fallbackReclaimer = "KsTestSoundReclaimerFallback";
    private readonly EntProtoId _victim = "KsTestSoundVictim";
    private readonly EntProtoId _crate = "KsTestSoundCrate";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSoundReclaimer
  components:
  - type: ApcPowerReceiver
  - type: Emagged
    emagType: Interaction
  - type: MaterialReclaimer
    scaleProcessSpeed: false
    minimumProcessDuration: 0
    cutOffSound: false
    sound:
      path: /Audio/Effects/saw.ogg
    mobSound:
      path: /Audio/Effects/explosion1.ogg

- type: entity
  id: KsTestSoundReclaimerFallback
  components:
  - type: ApcPowerReceiver
  - type: Emagged
    emagType: Interaction
  - type: MaterialReclaimer
    scaleProcessSpeed: false
    minimumProcessDuration: 0
    sound:
      path: /Audio/Effects/saw.ogg

- type: entity
  id: KsTestSoundVictim
  components:
  - type: MobState
  - type: Body

- type: entity
  id: KsTestSoundCrate
  components:
  - type: PhysicalComposition
";

    private EntityUid SpawnUnpowered(EntProtoId id, MapCoordinates? coordinates = null)
    {
        var uid = EntityUid.Invalid;
        Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(id, coordinates ?? MapCoordinates.Nullspace);
            SEntMan.System<PowerReceiverSystem>().SetNeedsPower(uid, false);
        }).Wait();
        Server.WaitRunTicks(5).Wait();
        return uid;
    }

    private EntityUid? StartProcess(EntityUid uid, EntProtoId itemId)
    {
        var reclaimerSystem = SEntMan.System<SharedMaterialReclaimerSystem>();
        var component = SEntMan.GetComponent<MaterialReclaimerComponent>(uid);
        var item = SEntMan.SpawnEntity(itemId, MapCoordinates.Nullspace);
        Assert.That(reclaimerSystem.TryStartProcessItem(uid, item, component), "reclaimer took the item");
        return component.Stream;
    }

    private string Reclaim(EntityUid uid, EntProtoId itemId)
    {
        var stream = StartProcess(uid, itemId);
        Assert.That(stream, Is.Not.Null, "a sound played");
        return SEntMan.GetComponent<AudioComponent>(stream!.Value).FileName;
    }

    private async Task WaitCooldown(EntityUid uid)
    {
        var cooldown = SComp<MaterialReclaimerComponent>(uid).SoundCooldown;
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int)Math.Ceiling(cooldown.TotalSeconds * tickRate) + 2);
    }

    [Test]
    public async Task ReclaimerPlaysMobSoundOnlyForMobs()
    {
        var crateReclaimer = SpawnUnpowered(_reclaimer);
        var victimReclaimer = SpawnUnpowered(_reclaimer);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Reclaim(crateReclaimer, _crate), Is.EqualTo("/Audio/Effects/saw.ogg"));
            Assert.That(Reclaim(victimReclaimer, _victim), Is.EqualTo("/Audio/Effects/explosion1.ogg"));
        });
    }

    [Test]
    public async Task ReclaimerFallsBackToItsSoundWhenMobSoundIsUnset()
    {
        var reclaimerUid = SpawnUnpowered(_fallbackReclaimer);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Reclaim(reclaimerUid, _victim), Is.EqualTo("/Audio/Effects/saw.ogg"),
                "a mob without a mobSound uses the reclaimer's normal sound");
        });
    }

    [Test]
    public async Task ReclaimerStopsItsPreviousSoundAndKeepsMobSoundTiming()
    {
        var reclaimerUid = SpawnUnpowered(_reclaimer);
        EntityUid firstStream = default;
        await Server.WaitAssertion(() =>
        {
            firstStream = StartProcess(reclaimerUid, _crate)!.Value;
            Assert.That(SEntMan.GetComponent<AudioComponent>(firstStream).FileName, Is.EqualTo("/Audio/Effects/saw.ogg"));

            // Inside the cooldown a second item reuses the current clip instead of stacking another one.
            Assert.That(StartProcess(reclaimerUid, _crate), Is.EqualTo(firstStream), "within the cooldown no new sound plays");
            Assert.That(SEntMan.IsQueuedForDeletion(firstStream), Is.False, "and the playing clip is kept");
        });

        await WaitCooldown(reclaimerUid);

        EntityUid mobStream = default;
        await Server.WaitAssertion(() =>
        {
            mobStream = StartProcess(reclaimerUid, _victim)!.Value;
            Assert.That(SEntMan.IsQueuedForDeletion(firstStream), "the previous clip stops before the mob sound starts");
            Assert.That(mobStream, Is.Not.EqualTo(firstStream));
            Assert.That(SEntMan.GetComponent<AudioComponent>(mobStream).FileName, Is.EqualTo("/Audio/Effects/explosion1.ogg"));
            Assert.That(SEntMan.GetComponent<MaterialReclaimerComponent>(reclaimerUid).Stream, Is.EqualTo(mobStream));
        });

        await WaitCooldown(reclaimerUid);

        await Server.WaitAssertion(() =>
        {
            var itemStream = StartProcess(reclaimerUid, _crate)!.Value;
            Assert.That(SEntMan.IsQueuedForDeletion(mobStream), "the mob clip stops before the next item sound starts");
            Assert.That(SEntMan.GetComponent<AudioComponent>(itemStream).FileName, Is.EqualTo("/Audio/Effects/saw.ogg"));
        });
    }

    [Test]
    public async Task RealRecyclerPlaysItsSoundsForItemsAndMobs()
    {
        var testMap = await Pair.CreateTestMap();
        var recyclerUid = SpawnUnpowered(Recycler, new MapCoordinates(new System.Numerics.Vector2(0.5f, 0.5f), testMap.MapId));
        EntityUid itemStream = default;
        await Server.WaitAssertion(() =>
        {
            var reclaimerSystem = SEntMan.System<SharedMaterialReclaimerSystem>();
            var reclaimer = SComp<MaterialReclaimerComponent>(recyclerUid);
            Assert.That(reclaimer.Powered, "setup: the recycler has power");
            Assert.That(reclaimerSystem.SetReclaimerEnabled(recyclerUid, true), "enabled");

            itemStream = StartProcess(recyclerUid, _crate)!.Value;
            Assert.That(SEntMan.GetComponent<AudioComponent>(itemStream).FileName, Is.EqualTo(GrindMaterials));

            var emagged = SEntMan.EnsureComponent<EmaggedComponent>(recyclerUid);
            emagged.EmagType = EmagType.Interaction;
            SEntMan.Dirty(recyclerUid, emagged);
        });

        await WaitCooldown(recyclerUid);

        await Server.WaitAssertion(() =>
        {
            var mobStream = StartProcess(recyclerUid, _victim)!.Value;
            Assert.That(SEntMan.IsQueuedForDeletion(itemStream), "the item clip stops before the mob sound starts");
            Assert.That(SEntMan.GetComponent<AudioComponent>(mobStream).FileName, Is.EqualTo(GrindPerson));
            Assert.That(SEntMan.GetComponent<AudioComponent>(mobStream).Params.Volume, Is.EqualTo(-3f).Within(0.001f),
                "the mob sound keeps its lowered volume");
        });
    }

    [Test]
    public async Task FloorAndWallVendingMachinesPlayTheVendingCollection()
    {
        var testMap = await Pair.CreateTestMap();
        var mapSystem = Server.System<SharedMapSystem>();
        var collectionFiles = Server.ProtoMan.Index(VendingDispense).PickFiles.Select(path => path.ToString()).ToHashSet();

        EntityUid floorUid = default;
        EntityUid wallUid = default;
        await Server.WaitAssertion(() =>
        {
            // Two tiles so the machines are not stacked in the same spot.
            mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(1, 0), new Tile(1));
            floorUid = SEntMan.SpawnEntity(FloorVendor, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            wallUid = SEntMan.SpawnEntity(WallVendor, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));
            foreach (var uid in new[] { floorUid, wallUid })
                SEntMan.System<PowerReceiverSystem>().SetNeedsPower(uid, false);
        });
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var vendingSystem = SEntMan.System<SharedVendingMachineSystem>();
            foreach (var (uid, label) in new[] { (floorUid, "floor"), (wallUid, "wall") })
            {
                var vendor = SComp<VendingMachineComponent>(uid);
                var sound = (SoundCollectionSpecifier)vendor.SoundVend;
                Assert.That(sound.Collection, Is.EqualTo(VendingDispense), $"{label} machine uses the vending collection");

                var entry = vendor.Inventory.Values.First(entry => entry.Amount > 0);
                var before = SEntMan.AllEntities<AudioComponent>().Select(audio => audio.Owner).ToHashSet();
                vendingSystem.TryEjectVendorItem(uid, InventoryType.Regular, entry.ID, throwItem: false);

                var played = SEntMan.AllEntities<AudioComponent>()
                    .Where(audio => !before.Contains(audio.Owner) && !SEntMan.IsQueuedForDeletion(audio.Owner))
                    .Select(audio => audio.Comp.FileName)
                    .ToList();
                Assert.That(played, Has.Count.EqualTo(1), $"{label} machine played one vend sound");
                Assert.That(collectionFiles, Does.Contain(played[0]), $"{label} machine played a file from the collection");
            }
        });
    }

    [Test]
    public async Task PartialsMergeWithUpstreamData()
    {
        await Server.WaitAssertion(() =>
        {
            var protoMan = Server.ProtoMan;

            // recycler: new sounds, upstream's saw volume and whitelist kept, mob sound fixed at -3
            var recycler = protoMan.Index(Recycler).Components["MaterialReclaimer"].Component;
            var reclaimer = (MaterialReclaimerComponent)recycler;
            Assert.That(((SoundPathSpecifier)reclaimer.Sound!).Path.ToString(), Is.EqualTo(GrindMaterials));
            Assert.That(((SoundPathSpecifier)reclaimer.MobSound!).Path.ToString(), Is.EqualTo(GrindPerson));
            Assert.That(reclaimer.Sound!.Params.Volume, Is.EqualTo(-3f), "upstream's volume kept");
            Assert.That(reclaimer.MobSound!.Params.Volume, Is.EqualTo(-3f), "mob sound volume");
            Assert.That(reclaimer.Whitelist, Is.Not.Null, "upstream's whitelist kept");

            // vending: the abstract parents' collection reaches a machine that doesn't set its own, upstream's data
            // stays, and a machine with its own sound keeps it
            var collection = protoMan.Index(VendingDispense).PickFiles.Select(p => p.ToString()).ToList();
            Assert.That(collection, Does.Contain("/Audio/Machines/machine_vend.ogg"));
            Assert.That(collection, Does.Contain("/Audio/_KS14/Machines/Vending/soda_vend.ogg"));
            foreach (var id in new[] { FloorVendor, WallVendor })
            {
                var vendor = (VendingMachineComponent)protoMan.Index(id).Components["VendingMachine"].Component;
                Assert.That(vendor.SoundVend, Is.InstanceOf<SoundCollectionSpecifier>(), $"{id}: vending collection");
                Assert.That(((SoundCollectionSpecifier)vendor.SoundVend).Collection, Is.EqualTo("KsVendingDispense"), $"{id}: collection id");
            }

            var condiments = (VendingMachineComponent)protoMan.Index(FloorVendor).Components["VendingMachine"].Component;
            Assert.That(condiments.PackPrototypeId.ToString(), Is.EqualTo("CondimentInventory"), "upstream's pack kept");
            var wall = (VendingMachineComponent)protoMan.Index(WallVendor).Components["VendingMachine"].Component;
            Assert.That(wall.PackPrototypeId.ToString(), Is.EqualTo("NanoMedCivilianWallInventory"), "wall machine's pack kept");
            var coffee = (VendingMachineComponent)protoMan.Index(Coffee).Components["VendingMachine"].Component;
            Assert.That(coffee.SoundVend, Is.InstanceOf<SoundPathSpecifier>(), "own sound kept");

            // pumps, and their layered variants through the parent: upstream's data stays, the flag sound is silent
            foreach (var pumpId in Pumps)
            {
                var prototype = protoMan.Index(pumpId);
                var ambient = (AmbientSoundComponent)prototype.Components["AmbientSound"].Component;
                Assert.That(ambient.Range, Is.EqualTo(0f), $"{pumpId}: ambient sound kept silent");
                Assert.That(ambient.Volume, Is.EqualTo(-9f), $"{pumpId}: upstream's volume kept");
                Assert.That(((SoundPathSpecifier)ambient.Sound).Path.ToString(), Is.EqualTo("/Audio/Ambience/Objects/gas_pump.ogg"),
                    $"{pumpId}: upstream's sound kept");
                Assert.That(prototype.Components.ContainsKey("KsPumpSounds"), $"{pumpId}: sounds component");
            }
        });
    }
}
