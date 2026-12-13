#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Power.EntitySystems;
using Robust.Shared.Timing;
using Content.Shared.Audio;
using Content.Shared.Materials;
using Content.Shared.VendingMachines;
using NUnit.Framework;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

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

    private static readonly EntProtoId[] Pumps = ["GasPressurePump", "GasVolumePump"];
    private const string PumpSound = "/Audio/_KS14/Machines/FuelPump/fuel_pump_active.ogg";
    private static readonly EntProtoId Recycler = "Recycler";
    private static readonly EntProtoId Condiments = "VendingMachineCondiments";
    private static readonly EntProtoId Coffee = "VendingMachineCoffee";
    private static readonly ProtoId<SoundCollectionPrototype> VendingDispense = "KsVendingDispense";
    private readonly EntProtoId _reclaimer = "KsTestSoundReclaimer";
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
    sound:
      path: /Audio/Effects/saw.ogg
    mobSound:
      path: /Audio/Effects/explosion1.ogg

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

    private EntityUid SpawnUnpowered(EntProtoId id)
    {
        var uid = EntityUid.Invalid;
        Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(id, MapCoordinates.Nullspace);
            SEntMan.System<PowerReceiverSystem>().SetNeedsPower(uid, false);
        }).Wait();
        Server.WaitRunTicks(5).Wait();
        return uid;
    }

    private string? Reclaim(EntityUid uid, EntProtoId itemId)
    {
        var reclaimerSystem = SEntMan.System<SharedMaterialReclaimerSystem>();
        var item = SEntMan.SpawnEntity(itemId, MapCoordinates.Nullspace);
        Assert.That(reclaimerSystem.TryStartProcessItem(uid, item, SEntMan.GetComponent<MaterialReclaimerComponent>(uid)), "reclaimer took the item");
        var stream = SEntMan.GetComponent<MaterialReclaimerComponent>(uid).Stream;
        Assert.That(stream, Is.Not.Null, "a sound played");
        return SEntMan.GetComponent<AudioComponent>(stream!.Value).FileName;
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
    public async Task PartialsMergeWithUpstreamData()
    {
        await Server.WaitAssertion(() =>
        {
            var protoMan = Server.ProtoMan;

            // recycler: new sounds, upstream's saw volume and whitelist kept
            var recycler = protoMan.Index(Recycler).Components["MaterialReclaimer"].Component;
            var reclaimer = (MaterialReclaimerComponent)recycler;
            Assert.That(((SoundPathSpecifier)reclaimer.Sound!).Path.ToString(), Is.EqualTo(GrindMaterials));
            Assert.That(((SoundPathSpecifier)reclaimer.MobSound!).Path.ToString(), Is.EqualTo(GrindPerson));
            Assert.That(reclaimer.Sound!.Params.Volume, Is.EqualTo(-3f), "upstream's volume kept");
            Assert.That(reclaimer.Whitelist, Is.Not.Null, "upstream's whitelist kept");

            // vending: the abstract parent's collection reaches a machine that doesn't set its own, upstream's data stays,
            // and a machine with its own sound keeps it
            var condiments = (VendingMachineComponent)protoMan.Index(Condiments).Components["VendingMachine"].Component;
            var collection = protoMan.Index(VendingDispense).PickFiles.Select(p => p.ToString()).ToList();
            Assert.That(((SoundCollectionSpecifier)condiments.SoundVend).Collection, Is.EqualTo("KsVendingDispense"));
            Assert.That(collection, Does.Contain("/Audio/Machines/machine_vend.ogg"));
            Assert.That(collection, Does.Contain("/Audio/_KS14/Machines/Vending/soda_vend.ogg"));
            Assert.That(condiments.PackPrototypeId.ToString(), Is.EqualTo("CondimentInventory"), "upstream's pack kept");
            var coffee = (VendingMachineComponent)protoMan.Index(Coffee).Components["VendingMachine"].Component;
            Assert.That(coffee.SoundVend, Is.InstanceOf<SoundPathSpecifier>(), "own sound kept");

            // pumps: only the sound changes, upstream's volume, range and enabled stay
            foreach (var pumpId in Pumps)
            {
                var ambient = (AmbientSoundComponent)protoMan.Index(pumpId).Components["AmbientSound"].Component;
                Assert.That(((SoundPathSpecifier)ambient.Sound).Path.ToString(), Is.EqualTo(PumpSound), $"{pumpId}: new sound");
                Assert.That(ambient.Volume, Is.EqualTo(-9f), $"{pumpId}: upstream's volume kept");
                Assert.That(ambient.Range, Is.EqualTo(5f), $"{pumpId}: upstream's range kept");
                Assert.That(ambient.Enabled, Is.False, $"{pumpId}: upstream's enabled kept");
            }
        });
    }
}
