#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Atmos;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Audio.ContinuousSound;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Audio;
using Robust.Shared.Timing;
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

    private static readonly EntProtoId[] Pumps = ["GasPressurePump", "GasVolumePump", "GasPressurePumpAlt1"];
    private readonly ProtoId<KsContinuousSoundPrototype> _pumpIdle = "KsPumpIdle";
    private readonly ProtoId<KsContinuousSoundPrototype> _pumpActive = "KsPumpActive";
    private readonly EntProtoId _pump = "KsTestSoundPump";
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

- type: entity
  id: KsTestSoundPump
  components:
  - type: ApcPowerReceiver
  - type: GasPressurePump
    enabled: false
  - type: AmbientSound
    enabled: false
    range: 0
    sound:
      path: /Audio/Effects/saw.ogg
  - type: KsPumpSounds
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
    public async Task PumpSoundsFollowState()
    {
        var uid = SpawnUnpowered(_pump);
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsPumpSoundsSystem>();
            var sounds = SEntMan.System<KsSharedContinuousSoundSystem>();
            var pump = SEntMan.GetComponent<GasPressurePumpComponent>(uid);
            var ambientSystem = SEntMan.System<SharedAmbientSoundSystem>();

            void Check(bool idle, bool active, string why)
            {
                system.UpdateState((uid, SEntMan.GetComponent<KsPumpSoundsComponent>(uid)));
                Assert.That(sounds.IsActive(uid, _pumpIdle), Is.EqualTo(idle), $"{why}: idle");
                Assert.That(sounds.IsActive(uid, _pumpActive), Is.EqualTo(active), $"{why}: active");
            }

            Check(false, false, "off");

            pump.Enabled = true;
            Check(true, false, "running, moving nothing");

            // the pump systems switch the pump's own ambience on when gas moves
            ambientSystem.SetAmbience(uid, true);
            Check(false, true, "moving gas");

            ambientSystem.SetAmbience(uid, false);
            pump.Enabled = false;
            Check(false, false, "off again");

            pump.Enabled = true;
            SEntMan.GetComponent<Content.Server.Power.Components.ApcPowerReceiverComponent>(uid).Powered = false;
            Check(false, false, "unpowered");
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

            // pumps, and their layered variants through the parent
            foreach (var id in Pumps)
            {
                var prototype = protoMan.Index(id);
                var ambient = (AmbientSoundComponent)prototype.Components["AmbientSound"].Component;
                Assert.That(ambient.Range, Is.EqualTo(0f), $"{id}: ambient sound kept silent");
                Assert.That(ambient.Volume, Is.EqualTo(-9f), $"{id}: upstream's volume kept");
                Assert.That(((SoundPathSpecifier)ambient.Sound).Path.ToString(), Is.EqualTo("/Audio/Ambience/Objects/gas_pump.ogg"), $"{id}: upstream's sound kept");
                Assert.That(prototype.Components.ContainsKey("KsPumpSounds"), $"{id}: sounds component");
            }
        });
    }
}
