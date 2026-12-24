using System.Collections.Generic;
using System.Linq;
using System.Text;
using Content.Client._KS14.Flood.Hive;
using Content.Client._KS14.Flood.Labels;
using Content.Client._KS14.Flood.Overseer;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Popups;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Localizations;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsSharedFloodHiveStatusSystem))]
public sealed class KsFloodHiveUiTest : InteractionTest
{
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    private readonly EntProtoId _formless = "KsFloodHivePanelFormless";
    private static readonly EntProtoId RallyMarker = "KsFloodRallyMarker";
    private static readonly EntProtoId AttackMarker = "KsFloodAttackMarker";
    private static readonly EntProtoId View = "KsFloodView";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsFloodHivePanelFormless
  components:
  - type: UserInterface
    interfaces:
      enum.KsFloodUiKey.Hive:
        type: KsFloodHiveBoundUserInterface

# The panel lists every form's evolutions, so this gives it one of a known stage.
- type: entity
  parent: KsFloodActionEvolveStalker
  id: KsTestFloodHivePanelActionEvolve
  components:
  - type: InstantAction
    event: !type:KsFloodEvolveActionEvent
      prototype: KsFloodStalker
      minimumStage: 1
      needsCarpet: true

- type: entity
  parent: KsFloodCombat
  id: KsTestFloodHivePanelForm
  components:
  - type: ActionGrant
    actions:
    - KsTestFloodHivePanelActionEvolve
";

    protected override string PlayerPrototype => "KsFloodOverseer";

    private KsFloodHiveWindow Window()
        => Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsFloodHiveWindow>().Single();

    private string Living()
        => Window().FindControl<KsTguiLabeledListItem>("Living").Text ?? string.Empty;

    /// <summary>The text of each evolution's cells, without the header.</summary>
    private List<string[]> EvolutionRows()
        => Window().FindControl<KsTguiTable>("Evolutions").Children.OfType<KsTguiTableRow>().Where(row => !row.Header)
            .Select(row => row.Children.OfType<Label>().Select(label => label.Text ?? string.Empty).ToArray()).ToList();

    private List<string> StageCells()
        => EvolutionRows().Select(row => row[2]).ToList();

    private string LockedText(int stage)
        => Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-evolution-locked", ("stage", stage));

    private async Task SetOpen(bool open)
    {
        await Server.WaitPost(() =>
        {
            var userInterfaceSystem = SEntMan.System<SharedUserInterfaceSystem>();
            if (open)
                userInterfaceSystem.OpenUi(SPlayer, KsFloodUiKey.Hive, SPlayer);
            else
                userInterfaceSystem.CloseUi(SPlayer, KsFloodUiKey.Hive, SPlayer);
        });
        await RunTicks(10);
    }

    [Test]
    public async Task PanelShowsTheHiveAsSoonAsItOpens()
    {
        await Server.WaitPost(() => SEntMan.System<KsFloodHiveSystem>().RequestCensus());
        await RunTicks(10);
        await Server.WaitPost(() => SEntMan.System<SharedUserInterfaceSystem>().OpenUi(SPlayer, KsFloodUiKey.Hive, SPlayer));

        var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsFloodHiveWindow>();
        for (var attempt = 0; attempt < 100 && !windows.Any(); attempt++)
            await RunTicks(1);

        await Client.WaitAssertion(() =>
            Assert.That(Living(), Is.Not.Empty, "The panel was blank when it opened."));
    }

    [Test]
    public async Task PanelTracksStageProgressWithoutReplacingADraft()
    {
        const string draft = "protect the east vents";
        await SetOpen(true);
        await Client.WaitPost(() => Window().FindControl<LineEdit>("Input").Text = draft);

        const int tiles = 40;
        const int hosts = 3;
        const int lastHosts = 6;
        await Server.WaitPost(() =>
        {
            var hiveSystem = SEntMan.System<KsFloodHiveSystem>();
#pragma warning disable RA0002 // The hive has a fixed prototype.
            hiveSystem.EnsureHive().Comp.Stages =
            [
                new KsFloodStage { Carpet = tiles, InfectedHosts = hosts },
                new KsFloodStage { Carpet = tiles * 2, InfectedHosts = lastHosts },
            ];
#pragma warning restore RA0002
            hiveSystem.RequestCensus();
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-stage-remaining",
                ("stage", 1), ("tiles", tiles), ("hosts", hosts));
            Assert.That(Window().FindControl<RichTextLabel>("NextStage").GetMessage(), Is.EqualTo(expected));
            Assert.That(Window().FindControl<KsTguiProgressBar>("CarpetBar").MaxValue, Is.EqualTo(tiles));
            Assert.That(Window().FindControl<KsTguiProgressBar>("HostsBar").MaxValue, Is.EqualTo(hosts));
            Assert.That(StageCells(), Has.Some.EqualTo(LockedText(1)), "An evolution of a later stage should show as locked.");
        });

        await Server.WaitPost(() =>
        {
            var hiveSystem = SEntMan.System<KsFloodHiveSystem>();
            for (var i = 0; i < lastHosts; i++)
                hiveSystem.AddInfectedHost();

            hiveSystem.RequestCensus();
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-stage-complete");
            Assert.That(Window().FindControl<RichTextLabel>("NextStage").GetMessage(), Is.EqualTo(expected));
            Assert.That(Window().FindControl<LineEdit>("Input").Text, Is.EqualTo(draft));
            Assert.That(StageCells(), Has.None.EqualTo(LockedText(1)));
            Assert.That(StageCells(), Has.Some.EqualTo(
                Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-evolution-unlocked")));
        });
    }

    [TestCase("KsFloodCombat", "ks-flood-help-combat")]
    [TestCase("KsFloodStalker", "ks-flood-help-stalker")]
    [TestCase("KsFloodVanguard", "ks-flood-help-vanguard")]
    public async Task CombatFormsHaveDistinctGuidance(string prototypeId, string helpKey)
    {
        await SetOpen(true);
        EntityUid formUid = default;
        await Server.WaitPost(() => formUid = SEntMan.SpawnEntity(prototypeId, SEntMan.GetCoordinates(PlayerCoords)));
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var window = Window();
            var clientFormUid = CEntMan.GetEntity(SEntMan.GetNetEntity(formUid));
            window.SetForm((clientFormUid, CEntMan.GetComponent<KsFloodFormComponent>(clientFormUid)));
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString(helpKey);
            Assert.That(window.FindControl<RichTextLabel>("Role").GetMessage(), Is.EqualTo(expected));
            Assert.That(window.FindControl<BoxContainer>("Editor").Visible, Is.False);
        });
    }

    [Test]
    public async Task PanelKeepsReportingToADeadMember()
    {
        await SetOpen(true);
        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(SPlayer, MobState.Dead));
        await RunSeconds(2);
        var before = Living();

        await Server.WaitPost(() => SEntMan.SpawnEntity(Constructor, SEntMan.GetCoordinates(PlayerCoords)));
        await RunSeconds(2);
        await Client.WaitAssertion(() =>
            Assert.That(Living(), Is.Not.EqualTo(before), "A dead member's open panel should not freeze."));
    }

    [Test]
    public async Task EnterSubmitsTheDirective()
    {
        const string directive = "hold the chapel";
        await SetOpen(true);
        var input = Window().FindControl<LineEdit>("Input");
        await Client.WaitPost(() => input.Text = directive);
        await Client.WaitPost(() => input.GrabKeyboardFocus());
        await ClickControl(input, EngineKeyFunctions.TextSubmit);
        await RunTicks(5);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodHiveSystem>().GetState().Directive, Is.EqualTo(directive)));
    }

    [Test]
    public async Task DirectiveIsPredictedAndTheCooldownAnswered()
    {
        // Far longer than the test, so the second directive is always inside it.
        await Server.WaitPost(() =>
        {
            var hiveSystem = SEntMan.System<KsFloodHiveSystem>();
#pragma warning disable RA0002 // The hive has a fixed prototype.
            hiveSystem.EnsureHive().Comp.DirectiveCooldown = TimeSpan.FromMinutes(1);
#pragma warning restore RA0002
            hiveSystem.RequestCensus();
        });
        await RunTicks(10);
        await SetOpen(true);

        foreach (var text in new[] { "first", "second" })
        {
            await Client.WaitPost(() => Window().FindControl<LineEdit>("Input").Text = text);
            await PressSubmit();
        }

        // No ticks have run since, so the server has had neither.
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodHiveSystem>().GetState().Directive, Is.Not.EqualTo("first")));
        await Client.WaitAssertion(() =>
        {
            Assert.That(Window().FindControl<RichTextLabel>("Directive").GetMessage(), Is.EqualTo("first"));
            Assert.That(CountCooldownPopups(), Is.EqualTo(1), "A directive dropped by the cooldown should say so.");
        });
        await RunTicks(15);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsFloodHiveSystem>().GetState().Directive, Is.EqualTo("first")));
        await Client.WaitAssertion(() => Assert.That(CountCooldownPopups(), Is.EqualTo(1)));
    }

    private int CountCooldownPopups()
    {
        var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-directive-cooldown");
        return CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text.StartsWith(expected)).Sum(label => label.Repeats);
    }

    private async Task PressSubmit()
    {
        var button = Window().FindControl<Button>("Submit");
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var position = new ScreenCoordinates(button.GlobalPixelPosition + button.PixelSize / 2,
                button.Window?.Id ?? default);
            await Client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, position, default,
                position.Position / button.UIScale - button.GlobalPosition, position.Position - button.GlobalPixelPosition));
        }
    }

    [Test]
    public async Task DirectiveFromAnOverseerUnableToActIsAnswered()
    {
        await SetOpen(true);
        await Server.WaitPost(() => SEntMan.EnsureComponent<StunnedComponent>(SPlayer));
        await RunTicks(5);
        await Client.WaitPost(() => CEntMan.System<SharedUserInterfaceSystem>().ClientSendUiMessage(
            ClientSession!.AttachedEntity!.Value, KsFloodUiKey.Hive, new KsFloodDirectiveMessage("rise")));
        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-directive-unable");
            Assert.That(CEntMan.System<PopupSystem>().WorldLabels.Select(label => label.Text),
                Has.Some.StartsWith(expected), "A refused directive should say so.");
        });
    }

    [Test]
    public async Task PanelOpensFromInsideAContainer()
    {
        await Server.WaitAssertion(() =>
        {
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var holderUid = SEntMan.SpawnEntity(null, SEntMan.GetCoordinates(PlayerCoords));
            var container = containerSystem.EnsureContainer<Robust.Shared.Containers.Container>(holderUid, "holder");
            Assert.That(containerSystem.Insert(SPlayer, container), Is.True);

            var hiveAction = new KsFloodHiveActionEvent { Performer = SPlayer };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, (object)hiveAction);
            Assert.That(hiveAction.Handled, Is.True);
        });
    }

    [Test]
    public async Task PanelOpensOnAnEntityWithoutAForm()
    {
        EntityUid panel = default;
        await Server.WaitPost(() => panel = SEntMan.SpawnEntity(_formless, SEntMan.GetCoordinates(PlayerCoords)));
        // The client has to know the entity before it opens, or it opens its interface twice.
        await RunTicks(5);
        await Server.WaitPost(() => SEntMan.System<SharedUserInterfaceSystem>().OpenUi(panel, KsFloodUiKey.Hive, SPlayer));
        await RunTicks(5);

        await Client.WaitAssertion(() => Assert.That(Window().IsOpen));
    }

    [Test]
    public async Task PanelListsEveryEvolutionAFormIsGranted()
    {
        await SetOpen(true);
        await Client.WaitAssertion(() =>
        {
            var factory = Client.EntMan.ComponentFactory;
            var localizationManager = Client.ResolveDependency<ContentLocalizationManager>();
            var rows = EvolutionRows();
            var carpetRequired = Client.ResolveDependency<ILocalizationManager>().GetString("ks-flood-evolution-carpet-required");
            var targets = 0;
            foreach (var prototype in Client.ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (!prototype.TryComp<KsFloodFormComponent>(out _, factory))
                    continue;

                var actionIds = new List<EntProtoId>();
                if (prototype.TryComp<ActionGrantComponent>(out var actionGrantComponent, factory))
                    actionIds.AddRange(actionGrantComponent.Actions);

                if (prototype.TryComp<KsFloodSuccessorComponent>(out var successorComponent, factory))
                    actionIds.Add(successorComponent.Action);

                var source = localizationManager.GetLocalizedPrototypeName(prototype);
                source = char.ToUpperInvariant(source[0]) + source[1..];
                foreach (var actionId in actionIds)
                {
                    if (!Client.ProtoMan.Index(actionId).TryComp<InstantActionComponent>(out var actionComponent, factory) ||
                        actionComponent.Event is not KsFloodEvolveActionEvent evolveEvent)
                        continue;

                    targets++;
                    var name = localizationManager.GetLocalizedPrototypeName(Client.ProtoMan.Index(evolveEvent.Prototype));
                    name = char.ToUpperInvariant(name[0]) + name[1..];
                    // Forms that share a name, as test copies of live ones do, share rows that may differ.
                    var matching = rows.Where(cells => cells[0] == source && cells[1] == name).ToList();
                    Assert.That(matching, Is.Not.Empty, $"The panel leaves out an evolution of {prototype.ID}.");
                    Assert.That(matching.Select(row => row[3] == carpetRequired), Does.Contain(evolveEvent.NeedsCarpet));
                }
            }

            Assert.That(targets, Is.Not.Zero);
        });
    }

    private string MarkerLabel(EntProtoId markerId)
    {
        Assert.That(Client.ProtoMan.Index(markerId).TryComp<KsFloodOrderMarkerComponent>(out var markerComponent,
            Client.EntMan.ComponentFactory));
        return markerComponent.Label;
    }

    private string ViewLabel()
    {
        Assert.That(Client.ProtoMan.Index(View).TryComp<KsFloodViewComponent>(out var viewComponent,
            Client.EntMan.ComponentFactory));
        return viewComponent.Label;
    }

    [Test]
    public async Task OverlayFontHasEveryMarker()
    {
        await Client.WaitAssertion(() =>
        {
            var font = new VectorFont(
                Client.ResolveDependency<IResourceCache>().GetResource<FontResource>(KsFloodLabelOverlay.FontPath), 11);
            string[] markers =
            [
                ViewLabel(), MarkerLabel(RallyMarker), MarkerLabel(AttackMarker),
            ];
            Assert.That(markers, Has.All.Not.Empty, "There is no glyph to look for.");
            foreach (var rune in string.Concat(markers).EnumerateRunes())
            {
                Assert.That(font.GetCharMetrics(rune, 1f, fallback: false), Is.Not.Null,
                    $"The overlay's font has no glyph for U+{rune.Value:X4}.");
            }
        });
    }
}
