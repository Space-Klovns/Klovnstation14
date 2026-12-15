#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Exploits;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.UserInterface;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Vendors;

/// <summary>
///     Buying from a scenario vendor makes a sound, and so does stowing what it vended in the buyer's bag.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedCMAutomatedVendorSystem))]
public sealed class KsAutomatedVendorSoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string VendFile = "/Audio/Machines/machine_vend.ogg";
    private const string RustlePrefix = "/Audio/Effects/rustle";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId ScenarioVendor = "ColMarTechScenarioNanoplantNt";
    private static readonly EntProtoId ScenarioBase = "ColMarTechScenarioBase";
    private readonly EntProtoId _singleItemVendor = "KsTestVendorSoundSingleItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ColMarTechScenarioBase
  id: KsTestVendorSoundSingleItem
  components:
  - type: CMAutomatedVendor
    sections:
    - name: Items
      entries:
      - id: Pen
        amount: 5
";

    /// <summary>
    ///     Every scenario vendor has a vend sound.
    /// </summary>
    [Test]
    public async Task EveryScenarioVendorHasASound()
    {
        var protoMan = Pair.Server.ProtoMan;
        var checkedCount = 0;
        foreach (var proto in protoMan.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || !IsDescendantOf(protoMan, proto, ScenarioBase) ||
                !proto.TryGetComponent<CMAutomatedVendorComponent>(out var vendor, Pair.Server.EntMan.ComponentFactory))
                continue;

            checkedCount++;
            Assert.That(vendor.Sound, Is.Not.Null, $"{proto.ID} has no vend sound.");
        }

        Assert.That(checkedCount, Is.GreaterThan(0), "No scenario vendor was found, so this proves nothing.");
    }

    private static bool IsDescendantOf(IPrototypeManager protoMan, EntityPrototype proto, EntProtoId ancestor)
    {
        if (proto.ID == ancestor.Id)
            return true;

        if (proto.Parents == null)
            return false;

        foreach (var parent in proto.Parents)
        {
            if (protoMan.TryIndex<EntityPrototype>(parent, out var parentProto) && IsDescendantOf(protoMan, parentProto, ancestor))
                return true;
        }

        return false;
    }

    private static List<string> AudioFiles(IEntityManager entMan)
    {
        var files = new List<string>();
        var query = entMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audio))
        {
            if (entMan.IsQueuedForDeletion(uid) ||
                entMan.GetComponent<MetaDataComponent>(uid).EntityLifeStage >= EntityLifeStage.Terminating)
                continue;

            files.Add(audio.FileName);
        }

        return files;
    }

    /// <summary>
    ///     A purchase starts a vend sound, and a kit stowed into the bag it comes with starts a rustle.
    /// </summary>
    [Test]
    public async Task PurchasePlaysVendAndStowSounds()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        var entMan = server.EntMan;

        EntityUid humanUid = default;
        EntityUid vendorUid = default;

        await server.WaitPost(() =>
        {
            humanUid = entMan.SpawnAtPosition(Human, testMap.GridCoords);
            vendorUid = entMan.SpawnAtPosition(ScenarioVendor, testMap.GridCoords);
        });
        await Pair.RunTicksSync(2);

        var files = new HashSet<string>();
        await server.WaitPost(() =>
        {
            entMan.EventBus.RaiseLocalEvent(vendorUid, new CMVendorVendBuiMsg(0, 0, new List<int>())
            {
                Actor = humanUid,
                UiKey = CMAutomatedVendorUI.Key,
            });
            foreach (var file in AudioFiles(entMan))
                files.Add(file);
        });

        for (var i = 0; i < 6; i++)
        {
            await Pair.RunTicksSync(1);
            await server.WaitPost(() =>
            {
                foreach (var file in AudioFiles(entMan))
                    files.Add(file);
            });
        }

        Assert.That(files, Does.Contain(VendFile), "The purchase made no vend sound.");
        Assert.That(files, Has.Some.Matches<string>(file => file.StartsWith(RustlePrefix)), "Stowing the kit in the bag made no sound.");
    }

    /// <summary>
    ///     The buyer hears their vend sound from prediction at once, and the server's confirmation does not play a
    ///         second copy for them.
    /// </summary>
    [Test]
    public async Task PredictedPurchasePlaysOneVendSoundForTheBuyer()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid vendorUid = default;
        await server.WaitPost(() => vendorUid = SEntMan.SpawnEntity(ScenarioVendor, testMap.GridCoords));
        await Pair.RunTicksSync(3);

        await KsExploitUiHelper.OpenUiAsync(this, vendorUid, CMAutomatedVendorUI.Key, testMap.GridCoords);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(ToClientUid(vendorUid), CMAutomatedVendorUI.Key, out var bui),
                "the vendor UI is open on the client");
            bui!.SendPredictedMessage(new CMVendorVendBuiMsg(0, 0, new List<int>()));
        });

        // The client alone has run, so this sound cannot have come from the server.
        await Client.WaitRunTicks(2);
        await Client.WaitAssertion(() =>
        {
            var files = AudioFiles(CEntMan);
            Assert.That(files.Count(file => file == VendFile), Is.EqualTo(1),
                "the predicting client plays exactly one vend sound");
        });

        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var files = AudioFiles(CEntMan);
            Assert.That(files.Count(file => file == VendFile), Is.EqualTo(1),
                "server confirmation must not duplicate the predicted vend sound for the buyer");
        });
    }

    /// <summary>
    ///     Only items packed into worn storage make the storage insert sound; items going to a hand or the floor do not.
    /// </summary>
    [Test]
    public async Task HandAndFloorItemsPlayNoStorageSound()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid vendorUid = default;
        await server.WaitPost(() => vendorUid = SEntMan.SpawnEntity(_singleItemVendor, testMap.GridCoords));
        await Pair.RunTicksSync(3);

        var actorUid = await KsExploitUiHelper.OpenUiAsync(this, vendorUid, CMAutomatedVendorUI.Key, testMap.GridCoords);

        for (var i = 0; i < 3; i++)
        {
            await Client.WaitPost(() =>
            {
                Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(ToClientUid(vendorUid), CMAutomatedVendorUI.Key, out var bui),
                    "the vendor UI is open on the client");
                bui!.SendPredictedMessage(new CMVendorVendBuiMsg(0, 0, new List<int>()));
            });
            await Pair.RunTicksSync(4);
        }

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.EnumerateHeld(actorUid).Count(), Is.EqualTo(2), "two items go to the hands");

            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var vended = 0;
            var onFloor = 0;
            var query = SEntMan.AllEntityQueryEnumerator<RMCRecentlyVendedComponent>();
            while (query.MoveNext(out var itemUid, out _))
            {
                vended++;
                if (!containerSystem.IsEntityInContainer(itemUid))
                    onFloor++;
            }

            Assert.That(vended, Is.EqualTo(3), "three items were vended");
            Assert.That(onFloor, Is.EqualTo(1), "the third item goes to the floor");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(AudioFiles(CEntMan), Has.None.Matches<string>(file => file.StartsWith(RustlePrefix)),
                "items going to hands or the floor play no storage sound on the client");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(AudioFiles(SEntMan), Has.None.Matches<string>(file => file.StartsWith(RustlePrefix)),
                "items going to hands or the floor play no storage sound on the server");
        });
    }
}
