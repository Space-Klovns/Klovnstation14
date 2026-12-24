#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client._KS14.IconSmoothing;
using Content.Client.Popups;
using Content.Server.Gravity;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.IconSmoothing;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Alert;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using KsFloodViewSystem = Content.Client._KS14.Flood.Overseer.KsFloodViewSystem;
using Content.Shared.Pointing;
using Robust.Shared;
using Robust.Shared.Map;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Players see at once what their client can work out, and are told why an ability did nothing.
/// </summary>
public abstract class KsFloodFeedbackTest : KsFloodActionTest
{
    /// <summary>
    /// How many times the client has been shown a popup that is still up.
    /// </summary>
    protected int CountPopups(LocId id, params (string, object)[] arguments)
    {
        var text = Client.ResolveDependency<ILocalizationManager>().GetString(id, arguments);
        return CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text.StartsWith(text)).Sum(label => label.Repeats);
    }

    /// <summary>
    /// Uses an action, and checks the client before the server can have answered.
    /// </summary>
    protected async Task PredictAction(Func<BaseActionEvent?, bool> matches, Action<ActionComponent> assertion)
    {
        await Client.WaitAssertion(() =>
        {
            var actions = CEntMan.System<SharedActionsSystem>();
            var action = actions.GetActions(CPlayer).Single(a => matches(actions.GetEvent(a.Owner)));
            NetCoordinates? target = actions.GetEvent(action.Owner) is WorldTargetActionEvent
                ? CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates)
                : null;
            CEntMan.RaisePredictiveEvent(Request(CEntMan.GetNetEntity(action.Owner), target));
            assertion(action.Comp);
        });
    }

    protected bool IsCoolingDown(ActionComponent component)
        => CEntMan.System<SharedActionsSystem>().IsCooldownActive(component);
}

[TestOf(typeof(KsSharedFloodBuildingSystem))]
public sealed class KsFloodBuildRefusalTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsTestFloodRefusalConstructor";

    // Builds a tile away, and its ribbed wall waits for a stage that a fresh hive has not reached.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodConstructor
  id: KsTestFloodRefusalConstructor
  components:
  - type: KsFloodBuilder
    range: 2
  - type: ActionGrant
    actions:
    - KsTestFloodRefusalWallAction

# Its own structure, so that the action is not taken for the live one the builder also has.
- type: entity
  parent: KsFloodReinforcedWall
  id: KsTestFloodRefusalWall

- type: entity
  parent: KsBaseFloodBuildAction
  id: KsTestFloodRefusalWallAction
  components:
  - type: Action
    useDelay: 30
  - type: WorldTargetAction
    event: !type:KsFloodBuildActionEvent
      prototype: KsTestFloodRefusalWall
      minimumStage: 2
";

    [Test]
    public async Task ClientRefusesABlockedBuildAndSaysWhyOnce()
    {
        await Server.WaitPost(() => SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        await RunTicks(15);

        await PredictAction(ev => ev is KsFloodBuildActionEvent { Prototype.Id: "KsFloodCarpet" }, action =>
        {
            Assert.That(CountPopups("ks-flood-refused-occupied"), Is.EqualTo(1));
            Assert.That(IsCoolingDown(action), Is.False);
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(CountPopups("ks-flood-refused-occupied"), Is.EqualTo(1)));
    }

    [Test]
    public async Task ReinforcedWallWaitsForTheHivesStage()
    {
        static bool IsReinforced(BaseActionEvent? ev)
            => ev is KsFloodBuildActionEvent { Prototype.Id: "KsTestFloodRefusalWall" };

        const int stage = 2;
        await Server.WaitPost(() => SEntMan.System<KsFloodHiveSystem>().RequestCensus());
        await RunTicks(15);

        bool PreviewAllowed()
        {
            var actions = CEntMan.System<SharedActionsSystem>();
            var action = actions.GetActions(CPlayer).Single(a => IsReinforced(actions.GetEvent(a.Owner)));
            var target = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Offset(Vector2.UnitX);
            Assert.That(CEntMan.System<Content.Client._KS14.Flood.Biomass.KsFloodBuildingSystem>()
                .TryGetPreview(action.Owner, CPlayer, target, out var preview), Is.True);
            return preview.Allowed;
        }

        bool ServerBuilds()
        {
            var ev = new KsFloodBuildActionEvent
            {
                Performer = SPlayer,
                Prototype = "KsTestFloodRefusalWall",
                MinimumStage = stage,
                Target = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(Vector2.UnitX),
            };
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, ev);
            return ev.Handled;
        }

        await Client.WaitAssertion(() => Assert.That(PreviewAllowed(), Is.False, "The preview ignores the stage."));
        await PredictAction(IsReinforced, action =>
        {
            Assert.That(CountPopups("ks-flood-refused-stage", ("stage", stage)), Is.EqualTo(1));
            Assert.That(IsCoolingDown(action), Is.False);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerBuilds(), Is.False, "The server ignores the stage.");
            var hive = SEntMan.System<KsFloodHiveSystem>();
#pragma warning disable RA0002 // Reaching the stage for real takes a carpeted station.
            hive.EnsureHive().Comp.Stage = stage;
#pragma warning restore RA0002
            hive.RequestCensus();
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(PreviewAllowed(), Is.True, "The stage did not unlock the wall."));
        await Server.WaitAssertion(() => Assert.That(ServerBuilds(), Is.True));
    }

    [TestCase("KsFloodWall", "KsFloodWall", "WallSolid", "wall")]
    [TestCase("KsFloodReinforcedWall", "KsFloodReinforcedWall", "KsFloodReinforcedWall", "wall")]
    [TestCase("KsFloodWindow", "KsFloodWindow", "Window", "window")]
    public async Task BarriersSmoothWithEachOtherAndTheStations(string middle, string left, string right, string state)
    {
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            // On a row of its own, away from the player.
            for (var x = -1; x <= 1; x++)
                SEntMan.System<SharedMapSystem>().SetTile(MapData.Grid, new Vector2i(x, 5), MapData.Tile.Tile);
            SEntMan.SpawnAtPosition(left, new EntityCoordinates(MapData.Grid, -0.5f, 5.5f));
            uid = SEntMan.SpawnAtPosition(middle, new EntityCoordinates(MapData.Grid, 0.5f, 5.5f));
            SEntMan.SpawnAtPosition(right, new EntityCoordinates(MapData.Grid, 1.5f, 5.5f));
        });
        await RunTicks(15);
        await Client.WaitAssertion(() =>
        {
            var spriteComponent = CEntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(
                CEntMan.GetEntity(SEntMan.GetNetEntity(uid)));
            // Flood walls take one of several sets of states, by their tile.
            var expected = state;
            if (CEntMan.TryGetComponent<KsSmoothVariantsComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(uid)),
                    out var variantsComponent))
            {
                expected = variantsComponent.Bases[
                    KsSmoothVariantsSystem.PickVariant(new Vector2i(0, 5), variantsComponent.Bases.Count)];
            }

            // South-east, north-east, north-west, south-west. 1 is a neighbour counter-clockwise, 4 one clockwise.
            Assert.That(spriteComponent.AllLayers.Select(layer => layer.RsiState.Name),
                Is.EqualTo(new[] { $"{expected}1", $"{expected}4", $"{expected}1", $"{expected}4" }));
        });
    }
}

[TestOf(typeof(KsSharedFloodEvolutionSystem))]
public sealed class KsFloodEvolveRefusalTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsTestFloodRefusalCombat";

    // Needs carpet, and then a stage that a fresh hive has not reached.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodCombat
  id: KsTestFloodRefusalCombat
  components:
  - type: ActionGrant
    actions:
    - KsTestFloodRefusalEvolveAction

- type: entity
  parent: KsFloodStalker
  id: KsTestFloodRefusalStalker

- type: entity
  parent: BaseAction
  id: KsTestFloodRefusalEvolveAction
  components:
  - type: Action
    useDelay: 1
  - type: InstantAction
    event: !type:KsFloodEvolveActionEvent
      prototype: KsTestFloodRefusalStalker
      minimumStage: 2
      needsCarpet: true
";

    [Test]
    public async Task RefusalsOfClientAndServerBothGiveTheirReason()
    {
        // The client can see that there is no carpet.
        await PredictAction(ev => ev is KsFloodEvolveActionEvent { Prototype.Id: "KsTestFloodRefusalStalker" }, action =>
        {
            Assert.That(CountPopups("ks-flood-refused-carpet"), Is.EqualTo(1));
            Assert.That(IsCoolingDown(action), Is.False);
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(CountPopups("ks-flood-refused-carpet"), Is.EqualTo(1)));

        // The player's body has been told the hive's stage, so its client refuses that too.
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.System<KsFloodHiveSystem>().RequestCensus();
        });
        await RunTicks(15);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<KsFloodHiveStatusComponent>(CPlayer).Report, Is.Not.Null,
                "precondition: the client has the report"));
        const int stage = 2;
        await PredictAction(ev => ev is KsFloodEvolveActionEvent { Prototype.Id: "KsTestFloodRefusalStalker" }, _ =>
            Assert.That(CountPopups("ks-flood-refused-stage", ("stage", stage)), Is.EqualTo(1)));
        await RunTicks(15);
        await Client.WaitAssertion(() =>
            Assert.That(CountPopups("ks-flood-refused-stage", ("stage", stage)), Is.EqualTo(1)));
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(SPlayer), Is.True));
    }
}

[TestOf(typeof(KsSharedFloodViewSystem))]
public sealed class KsFloodOverseerFeedbackTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsTestFloodRefusalOverseer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodOverseer
  id: KsTestFloodRefusalOverseer
  components:
  - type: KsFloodOverseer
    orderRange: 5
    commandRange: 10
";

    /// <summary>
    /// Sets how long one of the player's actions cools down for.
    /// </summary>
    private void SetUseDelay<T>(TimeSpan useDelay) where T : BaseActionEvent
    {
        var actions = SEntMan.System<SharedActionsSystem>();
        var action = actions.GetActions(SPlayer).Single(a => actions.GetEvent(a.Owner) is T);
        actions.SetUseDelay((action, action), useDelay);
    }

    [Test]
    public async Task ClientLeavesTheViewWithoutWaiting()
    {
        await Server.WaitPost(() =>
        {
            SetUseDelay<KsFloodViewActionEvent>(TimeSpan.FromSeconds(1));
            SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
        });
        await RunTicks(15);
        await RequestAction(ev => ev is KsFloodViewActionEvent);
        // Until the view can be toggled again.
        await RunSeconds(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<EyeComponent>(CPlayer).Target, Is.Not.Null);
            Assert.That(CEntMan.HasComponent<RelayInputMoverComponent>(CPlayer), Is.True);
        });

        await PredictAction(ev => ev is KsFloodViewActionEvent, _ => AssertClientLeft());
        for (var i = 0; i < 15; i++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(AssertClientLeft);
        }

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer).Viewing, Is.False));
    }

    [Test]
    public async Task ClientEntersTheViewWithoutWaiting()
    {
        await Server.WaitPost(() => SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        await RunTicks(15);

        await PredictAction(ev => ev is KsFloodViewActionEvent, _ => AssertClientEntered());
        for (var i = 0; i < 15; i++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(AssertClientEntered);
        }

        await Server.WaitAssertion(() =>
        {
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            Assert.That(overseerComponent.Viewing, Is.True);
            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).Target, Is.EqualTo(overseerComponent.View));
        });
    }

    private void AssertClientEntered()
    {
        var overseerComponent = CEntMan.GetComponent<KsFloodOverseerComponent>(CPlayer);
        Assert.That(overseerComponent.Viewing, Is.True);
        Assert.That(CEntMan.GetComponent<EyeComponent>(CPlayer).Target, Is.EqualTo(overseerComponent.View));
        Assert.That(CEntMan.GetComponent<RelayInputMoverComponent>(CPlayer).RelayEntity, Is.EqualTo(overseerComponent.View));
        Assert.That(CEntMan.System<KsFloodViewSystem>().IsIdle(overseerComponent.View!.Value), Is.False);
    }

    [Test]
    public async Task ViewIsDeletedWithItsOverseer([Values] bool viewing, [Values] bool wholeEntity)
    {
        await Server.WaitPost(() => SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        await RunTicks(15);
        if (viewing)
            await RequestAction(ev => ev is KsFloodViewActionEvent);

        EntityUid viewUid = default;
        await Server.WaitAssertion(() =>
        {
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            Assert.That(overseerComponent.Viewing, Is.EqualTo(viewing));
            viewUid = overseerComponent.View!.Value;
            Assert.That(SEntMan.EntityExists(viewUid), Is.True);
            if (wholeEntity)
                SEntMan.QueueDeleteEntity(SPlayer);
            else
                SEntMan.RemoveComponent<KsFloodOverseerComponent>(SPlayer);
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(viewUid), Is.False);
            if (wholeEntity)
                return;

            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).Target, Is.Null);
            Assert.That(SEntMan.HasComponent<RelayInputMoverComponent>(SPlayer), Is.False);
        });
    }

    private void AssertClientLeft()
    {
        Assert.That(CEntMan.GetComponent<EyeComponent>(CPlayer).Target, Is.Null);
        Assert.That(CEntMan.HasComponent<RelayInputMoverComponent>(CPlayer), Is.False);
        Assert.That(CEntMan.GetComponent<KsFloodOverseerComponent>(CPlayer).Viewing, Is.False);
    }

    /// <summary>
    /// Pointing and the action are one order: the same range, and the same cooldown.
    /// </summary>
    [Test]
    public async Task PointingObeysTheOrderActionsRules()
    {
        await Server.WaitAssertion(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            SetUseDelay<KsFloodOrderActionEvent>(TimeSpan.FromSeconds(60));
            // Past the order range of 5.
            var distant = SEntMan.SpawnAtPosition("MobHuman", position.Offset(new Vector2(7f, 0f)));
            var near = SEntMan.SpawnAtPosition("MobHuman", position);
            var actions = SEntMan.System<SharedActionsSystem>();
            var order = actions.GetActions(SPlayer).Single(a => actions.GetEvent(a.Owner) is KsFloodOrderActionEvent);

            Point(distant);
            Assert.That(actions.IsCooldownActive(order.Comp), Is.False, "An order out of range was accepted.");
            Point(near);
            Assert.That(actions.IsCooldownActive(order.Comp), Is.True, "Pointing did not use the action's cooldown.");
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(CountPopups("ks-flood-refused-range"), Is.EqualTo(1)));
    }

    /// <summary>
    /// An order given while the last one cools down is dropped, rather than doubled.
    /// </summary>
    [Test]
    public async Task PointingWaitsForTheCooldown()
    {
        await Server.WaitAssertion(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            SetUseDelay<KsFloodOrderActionEvent>(TimeSpan.FromSeconds(60));
            var victim = SEntMan.SpawnAtPosition("MobHuman", position);
            SEntMan.SpawnAtPosition("KsFloodCombat", position);
            Point(victim);
            Assert.That(CountMarkers(), Is.EqualTo(1));
            Point(victim);
            Assert.That(CountMarkers(), Is.EqualTo(1), "Pointing again skipped the cooldown.");
        });
    }

    private void Point(EntityUid targetUid)
    {
        var ev = new AfterPointedAtEvent(targetUid);
        SEntMan.EventBus.RaiseLocalEvent(SPlayer, ref ev);
    }

    private int CountMarkers()
        => SEntMan.EntityQuery<KsFloodOrderMarkerComponent>().Count();
}

[TestOf(typeof(KsSharedFloodSporeTrapSystem))]
public sealed class KsFloodSporeWarningTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsTestFloodSporeVictim";

    // Fast enough to reach the trap in the time allowed, and the trap swells for longer than the test runs.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsTestFloodSporeVictim
  components:
  - type: MovementSpeedModifier
    baseWalkSpeed: 2.5
    baseSprintSpeed: 4.5

- type: entity
  parent: KsFloodSporeTrap
  id: KsTestFloodRefusalSporeTrap
  components:
  - type: KsFloodSporeTrap
    swellTime: 10
";

    private readonly EntProtoId _trapPrototype = "KsTestFloodRefusalSporeTrap";

    // Far enough that the client's guess of when its own key press took effect has been corrected by the server
    // before it gets there. A step it only finds while replaying an old tick shows no popup.
    private const int TrapDistance = 3;

    [Test]
    public async Task VictimIsWarnedOnceBeforeTheServerAnswers()
    {
        // The client has to run further ahead of the server than one tick for the difference to show.
        var config = Client.ResolveDependency<IConfigurationManager>();
        var oldBias = config.GetCVar(CVars.NetPredictTickBias);
        await Client.WaitPost(() => config.SetCVar(CVars.NetPredictTickBias, 4));

        EntityUid trap = default;
        await Server.WaitPost(() =>
        {
            var grid = MapData.Grid;
            var tile = MapSystem.TileIndicesFor(grid, grid.Comp, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = 1; x <= TrapDistance + 1; x++)
                MapSystem.SetTile(grid, tile + new Vector2i(x, 0), MapData.Tile.Tile);
            // Without gravity the walking mob would go nowhere.
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(grid);
            SEntMan.System<GravitySystem>().EnableGravity(grid, gravityComponent);
            trap = SEntMan.SpawnAtPosition(_trapPrototype, MapSystem.GridTileToLocal(grid, grid.Comp, tile + new Vector2i(TrapDistance, 0)));
        });
        await RunTicks(15);

        await SetMovementKey(DirectionFlag.East, BoundKeyState.Down);
        var warned = false;
        var swelling = false;
        for (var i = 0; i < Server.Timing.TickRate * 2 && !warned && !swelling; i++)
        {
            await RunTicks(1);
            await Client.WaitPost(() => warned = CountPopups("ks-flood-spores-swelling") > 0);
            await Server.WaitPost(() => swelling = SEntMan.GetComponent<KsFloodSporeTrapComponent>(trap).BurstAt != null);
        }

        Assert.That(warned, Is.True, "Nobody was warned.");
        Assert.That(swelling, Is.False, "The warning waited for the server.");
        await RunTicks(Server.Timing.TickRate / 2);
        await SetMovementKey(DirectionFlag.East, BoundKeyState.Up);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsFloodSporeTrapComponent>(trap).BurstAt, Is.Not.Null));
        await Client.WaitAssertion(() => Assert.That(CountPopups("ks-flood-spores-swelling"), Is.EqualTo(1)));
        await Client.WaitPost(() => config.SetCVar(CVars.NetPredictTickBias, oldBias));
    }
}

[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodLetGoTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsFloodInfector";

    [Test]
    public async Task PlayerIsToldTheHiveIsFullAndCanLetGo()
    {
        var hive = SEntMan.System<KsFloodHiveSystem>();
        var infectorComponent = SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer);
        var oldCap = 0;
        await Server.WaitAssertion(() =>
        {
            var corpse = SEntMan.SpawnAtPosition("MobHuman", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>().TryLatch((SPlayer, infectorComponent), corpse), Is.True);
#pragma warning disable RA0002 // Fill the hive, and skip most of the conversion.
            oldCap = hive.GetState().PopulationCap;
            hive.EnsureHive().Comp.PopulationCap = 0;
            infectorComponent.ConvertAt = Server.Timing.CurTime;
#pragma warning restore RA0002
        });

        await RunTicks(Server.Timing.TickRate);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CountPopups("ks-flood-conversion-held"), Is.EqualTo(1), "The player has to be told, once.");
            var latch = CEntMan.System<KsFloodLatchSystem>();
            Assert.That(latch.IsLatched(CPlayer), Is.True, "The player was made to let go.");
            CEntMan.RaisePredictiveEvent(new ClickAlertEvent("KsFloodLatched"));
            Assert.That(latch.IsLatched(CPlayer), Is.False, "The client waited for the server.");
        });

        await RunTicks(15);
        await Server.WaitAssertion(() =>
        {
            Assert.That(infectorComponent.Host, Is.Null, "The player is trapped on the corpse.");
#pragma warning disable RA0002
            hive.EnsureHive().Comp.PopulationCap = oldCap;
#pragma warning restore RA0002
        });
    }
}
