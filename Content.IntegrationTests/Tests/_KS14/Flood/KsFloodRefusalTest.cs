#nullable enable
using System.Linq;
using System.Numerics;
using Content.Client.Popups;
using Content.Server.Gravity;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Alert;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using KsFloodViewSystem = Content.Client._KS14.Flood.Overseer.KsFloodViewSystem;
using Content.Shared.Pointing;
using Robust.Shared;
using Robust.Shared.Map;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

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
    protected override string PlayerPrototype => "KsFloodConstructor";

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
}

[TestOf(typeof(KsSharedFloodEvolutionSystem))]
public sealed class KsFloodEvolveRefusalTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsFloodCombat";

    [Test]
    public async Task RefusalsOfClientAndServerBothGiveTheirReason()
    {
        // The client can see that there is no carpet.
        await PredictAction(ev => ev is KsFloodEvolveActionEvent { Prototype.Id: "KsFloodStalker" }, action =>
        {
            Assert.That(CountPopups("ks-flood-refused-carpet"), Is.EqualTo(1));
            Assert.That(IsCoolingDown(action), Is.False);
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => Assert.That(CountPopups("ks-flood-refused-carpet"), Is.EqualTo(1)));

        // Only the server knows the hive's stage.
        await Server.WaitPost(() => SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        await RunTicks(15);
        var stage = 0;
        await Server.WaitPost(() =>
        {
            var actions = SEntMan.System<SharedActionsSystem>();
            stage = actions.GetActions(SPlayer).Select(a => actions.GetEvent(a.Owner)).OfType<KsFloodEvolveActionEvent>()
                .Single(ev => ev.Prototype.Id == "KsFloodStalker").MinimumStage;
        });
        await RequestAction(ev => ev is KsFloodEvolveActionEvent { Prototype.Id: "KsFloodStalker" });
        await Client.WaitAssertion(() =>
            Assert.That(CountPopups("ks-flood-refused-stage", ("stage", stage)), Is.EqualTo(1)));
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(SPlayer), Is.True));
    }
}

[TestOf(typeof(KsSharedFloodViewSystem))]
public sealed class KsFloodOverseerFeedbackTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsFloodOverseer";

    [Test]
    public async Task ClientLeavesTheViewWithoutWaiting()
    {
        await Server.WaitPost(() => SEntMan.SpawnAtPosition("KsFloodCarpet", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        await RunTicks(15);
        await RequestAction(ev => ev is KsFloodViewActionEvent);
        await RunTicks(Server.Timing.TickRate * 2);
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
    public async Task CameraGlidesToTheTileItsViewStepsTo()
    {
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var grid = MapData.Grid;
            var tile = maps.TileIndicesFor(grid.Owner, grid.Comp, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            foreach (var indices in new[] { tile, tile + new Vector2i(1, 0) })
            {
                maps.SetTile(grid.Owner, grid.Comp, indices, MapData.Tile.Tile);
                SEntMan.SpawnAtPosition("KsFloodCarpet", maps.GridTileToLocal(grid.Owner, grid.Comp, indices));
            }
        });
        await RunTicks(15);
        await RequestAction(ev => ev is KsFloodViewActionEvent);

        await Client.WaitAssertion(() =>
        {
            var viewSystem = CEntMan.System<KsFloodViewSystem>();
            var viewUid = CEntMan.GetComponent<KsFloodOverseerComponent>(CPlayer).View!.Value;
            var transformComponent = CEntMan.GetComponent<TransformComponent>(viewUid);
            var delay = (float)CEntMan.GetComponent<KsFloodViewComponent>(viewUid).StepDelay.TotalSeconds;
            viewSystem.FrameUpdate(0f);
            var start = transformComponent.LocalPosition.X;

            CEntMan.GetComponent<InputMoverComponent>(viewUid).HeldMoveButtons = MoveButtons.Right;
            viewSystem.Update(0f);
            var moved = transformComponent.LocalPosition.X - start;
            Assert.That(moved, Is.GreaterThan(0.5f), "precondition: the view stepped");

            viewSystem.FrameUpdate(0f);
            Assert.That(GetEyeOffset(), Is.EqualTo(-moved).Within(0.01f), "The camera left with the view.");
            viewSystem.FrameUpdate(delay / 2f);
            Assert.That(GetEyeOffset(), Is.GreaterThan(-moved + 0.1f).And.LessThan(-0.1f), "The camera is not between the tiles.");
            viewSystem.FrameUpdate(delay * 2f);
            Assert.That(GetEyeOffset(), Is.Zero.Within(0.01f), "The camera did not arrive.");
        });
    }

    private float GetEyeOffset()
    {
        var eyeComponent = CEntMan.GetComponent<EyeComponent>(CPlayer);
        CEntMan.System<SharedContentEyeSystem>().UpdateEyeOffset((CPlayer, eyeComponent));
        return eyeComponent.Offset.X;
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
            var range = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer).OrderRange;
            var distant = SEntMan.SpawnAtPosition("MobHuman", position.Offset(new Vector2(range + 2f, 0f)));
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
    protected override string PlayerPrototype => "MobHuman";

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
            trap = SEntMan.SpawnAtPosition("KsFloodSporeTrap", MapSystem.GridTileToLocal(grid, grid.Comp, tile + new Vector2i(TrapDistance, 0)));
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
            hive.GetState().PopulationCap = 0;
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
            hive.GetState().PopulationCap = oldCap;
#pragma warning restore RA0002
        });
    }
}
