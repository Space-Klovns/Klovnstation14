#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Construction;
using Content.Server.Construction.Components;
using Content.Shared._KS14.ConstructionEdgeDialogue;
using Content.Shared._KS14.Storage.RadialPick;
using Content.Shared.Foldable;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Standing;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     What surgery can be done with and where: operations under clothing still show but say what's in the way, sharp
///         things open an incision, a lit e-sword cauterises and LV wire clamps, the better hemostats switch to retractors, and
///         the surgery tray holds the tools and hands over the one picked.
/// </summary>
[TestOf(typeof(ConstructionSystem))]
public sealed class KsSurgeryKitTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string Patient = "MobHuman";
    private const string OpenIncision = "OpenIncision";
    private const string AmputateHandLeft = "AmputateHandLeft";

    [Test]
    public async Task CoveredOperationsShowButAreNotTaken()
    {
        await SpawnTarget(Patient);
        await LieDown();
        await SetNode(OpenIncision);
        await Server.WaitPost(() =>
        {
            var gloves = SEntMan.SpawnEntity("ClothingHandsGlovesColorBlack", SEntMan.GetComponent<TransformComponent>(STarget!.Value).Coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(STarget.Value, gloves, "gloves", silent: true, force: true), Is.True);
        });

        await OpenMenu();
        string? edgeId = null;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryGetUiState<KsConstructionEdgeMenuState>(STarget!.Value, KsConstructionEdgeMenuUiKey.Key, out var state), Is.True);
            edgeId = state!.Options.FirstOrDefault(option => option.Label.Id.EndsWith(AmputateHandLeft))?.Id;
            Assert.That(edgeId, Is.Not.Null, "amputating a gloved hand should still show in the menu");

            var ev = new KsConstructionEdgeMenuEdgePickedEvent(SPlayer, edgeId!);
            SEntMan.EventBus.RaiseLocalEvent(STarget.Value, ref ev);
            Assert.That(SEntMan.GetComponent<ConstructionComponent>(STarget.Value).EdgeIndex, Is.Null,
                "picking it with the glove on shouldn't start it");
        });
    }

    [Test]
    public async Task AGlassShardOpensAnIncision()
    {
        await SpawnTarget(Patient);
        await LieDown();
        await PlaceInHands("ShardGlass");
        await Interact();

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<ConstructionComponent>(STarget!.Value).Node, Is.EqualTo(OpenIncision),
                "a glass shard should open an incision, slowly"));
    }

    [Test]
    public async Task ALitESwordCauterisesAndLVWireClamps()
    {
        var sword = await SpawnServer("EnergySword");
        var wire = await SpawnServer("CableApcStack");

        await Server.WaitAssertion(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            Assert.That(toolSystem.HasQuality(sword, "Cauterisation"), Is.False, "an unlit e-sword shouldn't cauterise");
            Assert.That(toolSystem.HasQuality(wire, "Clamping"), Is.True, "LV wire should clamp");
        });

        await Server.WaitPost(() => SEntMan.System<ItemToggleSystem>().TryActivate(sword));
        await RunTicks(2);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedToolSystem>().HasQuality(sword, "Cauterisation"), Is.True, "a lit e-sword should cauterise"));
    }

    [Test]
    public async Task TheSurgeryTrayHoldsTheToolsAndFolds()
    {
        var tray = await SpawnServer("KsSurgeryTrayFilled");

        await Server.WaitAssertion(() =>
        {
            var storage = SEntMan.GetComponent<StorageComponent>(tray);
            Assert.That(storage.Container.ContainedEntities, Has.Count.EqualTo(6), "the filled tray should hold the six tools");

            var bun = SEntMan.SpawnEntity("FoodBreadBun", SEntMan.GetComponent<TransformComponent>(tray).Coordinates);
            Assert.That(SEntMan.System<SharedStorageSystem>().CanInsert(tray, bun, out _), Is.False, "the tray should only hold surgery tools");

            var foldable = SEntMan.GetComponent<FoldableComponent>(tray);
            Assert.That(foldable.IsFolded, Is.True, "the tray should spawn folded, to be carried");
            Assert.That(SEntMan.System<FoldableSystem>().TrySetFolded(tray, foldable, false), Is.True);
        });

        await Server.WaitAssertion(() =>
            Assert.That(HandSys.TryPickup(SPlayer, tray, checkActionBlocker: false), Is.False, "the cart should be pulled, not carried"));
    }

    [TestCase("KsHemostatAdvanced", "Retracting")]
    [TestCase("KsHemostatAlien", "Retracting")]
    [TestCase("KsSurgicalOmnitool", "Retracting")]
    [TestCase("KsSurgicalOmnitool", "Drilling")]
    [TestCase("KsSurgicalOmnitoolSyndicate", "Retracting")]
    public async Task ToolsSwitchToWhatTheirKitsLeaveOut(string prototype, string quality)
    {
        var tool = await SpawnServer(prototype);

        await Server.WaitAssertion(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            var entries = SEntMan.GetComponent<MultipleToolComponent>(tool).Entries.Length;
            for (var i = 0; i < entries && !toolSystem.HasQuality(tool, quality); i++)
                toolSystem.CycleMultipleTool(tool);

            Assert.That(toolSystem.HasQuality(tool, quality), Is.True, $"{prototype} should switch to {quality}");
        });
    }

    [Test]
    public async Task TheDrillDrills()
    {
        var drill = await SpawnServer("Drill");
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<SharedToolSystem>().HasQuality(drill, "Drilling"), Is.True));
    }

    [Test]
    public async Task TheTrayHandsOverTheToolPicked()
    {
        var tray = await SpawnServer("KsSurgeryTrayFilled");
        var saw = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            saw = SEntMan.GetComponent<StorageComponent>(tray).Container.ContainedEntities
                .First(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "Saw");
            SEntMan.System<SharedInteractionSystem>().InteractionActivate(SPlayer, tray);
        });
        await RunTicks(5);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<UserInterfaceSystem>().TryGetOpenUi(CEntMan.GetEntity(SEntMan.GetNetEntity(tray)), KsStorageRadialPickUiKey.Key, out var bui), Is.True,
                "activating the tray should offer its tools");
            bui!.SendPredictedMessage(new KsStorageRadialPickMessage(SEntMan.GetNetEntity(saw)));
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(HandSys.IsHolding(SPlayer, saw), Is.True, "the saw picked should be in hand"));
    }

    private async Task<EntityUid> SpawnServer(string prototype)
    {
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(prototype, SEntMan.GetCoordinates(TargetCoords)));
        await RunTicks(2);
        return uid;
    }

    private async Task LieDown()
    {
        await Server.WaitPost(() =>
            SEntMan.System<StandingStateSystem>().Down(STarget!.Value, playSound: false, dropHeldItems: false, force: true));
        await RunTicks(2);
    }

    private async Task SetNode(string node)
    {
        await Server.WaitPost(() => SEntMan.System<ConstructionSystem>().ChangeNode(STarget!.Value, null, node, false, null));
        await RunTicks(2);
    }

    private async Task OpenMenu()
    {
        await Server.WaitPost(() =>
        {
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            var verb = verbSystem.GetLocalVerbs(STarget!.Value, SPlayer, typeof(AlternativeVerb)).OrderByDescending(v => v.Priority).First();
            verbSystem.ExecuteVerb(verb, SPlayer, STarget.Value);
        });
        await RunTicks(5);
    }
}
