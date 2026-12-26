#nullable enable
using Content.IntegrationTests.Tests._KS14.SpawnPicker;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.NPC.HTN;
using Content.Shared.CombatMode;
using Content.Shared.Weapons.Melee;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Mind;
using Content.Shared.Station.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Infection;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

public abstract class KsFloodActionTest : InteractionTest
{
    [SetUp]
    public override async Task Setup()
    {
        await base.Setup();
        // InteractionTest starts on map coordinates. The outbreak spawner
        // attaches its winner to the grid, including a scout without physics.
        await Server.WaitPost(() => Transform.AttachToGridOrMap(SPlayer));
        await RunTicks(5);
    }

    /// <summary>
    /// Has the client use an action, aimed at its own coordinates if the action takes a target.
    /// </summary>
    protected async Task RequestAction(Func<BaseActionEvent?, bool> matches)
    {
        NetEntity action = default;
        NetCoordinates? target = null;
        await Server.WaitAssertion(() =>
        {
            var actions = SEntMan.System<SharedActionsSystem>();
            var granted = actions.GetActions(SPlayer).Single(a => matches(actions.GetEvent(a.Owner)));
            action = SEntMan.GetNetEntity(granted.Owner);
            if (actions.GetEvent(granted.Owner) is WorldTargetActionEvent)
                target = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
        });
        await RequestAction(action, target);
    }

    /// <summary>
    /// Has the client use an action, aimed somewhere if it takes a target.
    /// </summary>
    protected async Task RequestAction(NetEntity action, NetCoordinates? target)
    {
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(Request(action, target)));
        await RunTicks(15);
    }

    protected static RequestPerformActionEvent Request(NetEntity action, NetCoordinates? target)
        => target is { } coordinates ? new(action, coordinates) : new(action);
}

[TestOf(typeof(KsSharedFloodFormSystem))]
public sealed class KsFloodPredictionTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    // Two traps within reach of a third make it one too many; with one of them gone there is room again.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodSporeTrap
  id: KsTestFloodPinnedSporeTrap
  components:
  - type: KsFloodSporeTrap
    crowdLimit: 2
    crowdRadius: 3
    minSpacing: 1

- type: entity
  parent: KsBaseFloodBuildAction
  id: KsTestFloodPredictionActionSporeTrap
  components:
  - type: Action
    useDelay: 60
  - type: WorldTargetAction
    event: !type:KsFloodBuildActionEvent
      prototype: KsTestFloodPinnedSporeTrap
";

    private readonly EntProtoId _trapPrototype = "KsTestFloodPinnedSporeTrap";
    private readonly EntProtoId _trapAction = "KsTestFloodPredictionActionSporeTrap";

    private static NetEntity[] Floors(IEntityManager entities)
    {
        var floors = new List<NetEntity>();
        var query = entities.AllEntityQueryEnumerator<KsFloodCarpetComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!entities.IsQueuedForDeletion(uid))
                floors.Add(entities.GetNetEntity(uid));
        }

        return floors.ToArray();
    }

    private static int CountTraps(IEntityManager entities)
    {
        var count = 0;
        var query = entities.AllEntityQueryEnumerator<KsFloodSporeTrapComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!entities.IsQueuedForDeletion(uid))
                count++;
        }

        return count;
    }

    [Test]
    public async Task SporeDensityLimitReconcilesWithoutConsumingCooldown()
    {
        EntityUid first = default;
        NetEntity action = default;
        await Server.WaitAssertion(() =>
        {
            var grid = MapData.Grid;
            var tile = MapSystem.TileIndicesFor(grid, grid.Comp, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = 1; x <= 2; x++)
            {
                var nearby = tile + new Vector2i(x, 0);
                MapSystem.SetTile(grid, nearby, MapData.Tile.Tile);
                var trap = SEntMan.SpawnAtPosition(_trapPrototype, MapSystem.GridTileToLocal(grid, grid.Comp, nearby));
                if (x == 1)
                    first = trap;
            }

            var actions = SEntMan.System<SharedActionsSystem>();
            action = SEntMan.GetNetEntity(actions.AddAction(SPlayer, _trapAction)!.Value);
        });
        await RunTicks(15);

        // Both peers know about the anchored traps. A rejected action must
        // leave the cooldown free, rather than predicting a third trap.
        await RequestAction(ev => ev is KsFloodBuildActionEvent { Prototype.Id: "KsTestFloodPinnedSporeTrap" });
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountTraps(SEntMan), Is.EqualTo(2));
            Assert.That(SEntMan.System<SharedActionsSystem>().IsCooldownActive(
                SEntMan.GetComponent<ActionComponent>(SEntMan.GetEntity(action))), Is.False);
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CountTraps(CEntMan), Is.EqualTo(2));
            Assert.That(CEntMan.System<SharedActionsSystem>().IsCooldownActive(
                CEntMan.GetComponent<ActionComponent>(CEntMan.GetEntity(action))), Is.False);
        });

        await Server.WaitPost(() => SEntMan.DeleteEntity(first));
        await RunTicks(15);
        await RequestAction(ev => ev is KsFloodBuildActionEvent { Prototype.Id: "KsTestFloodPinnedSporeTrap" });
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountTraps(SEntMan), Is.EqualTo(2));
            Assert.That(SEntMan.System<SharedActionsSystem>().IsCooldownActive(
                SEntMan.GetComponent<ActionComponent>(SEntMan.GetEntity(action))), Is.True);
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CountTraps(CEntMan), Is.EqualTo(2));
            Assert.That(CEntMan.System<SharedActionsSystem>().IsCooldownActive(
                CEntMan.GetComponent<ActionComponent>(CEntMan.GetEntity(action))), Is.True);
        });
    }

    [Test]
    public async Task RepeatedFloorInputReconcilesToOneServerFloor()
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => config.SetCVar(CVars.NetPredictTickBias, 4));
        await RunTicks(5);

        NetEntity action = default;
        NetCoordinates target = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Floors(SEntMan), Is.Empty);
            target = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var actions = SEntMan.System<SharedActionsSystem>();
            var floor = actions.GetActions(SPlayer).Single(a =>
                actions.GetEvent(a.Owner) is KsFloodBuildActionEvent { Prototype.Id: "KsFloodCarpet" });
            action = SEntMan.GetNetEntity(floor.Owner);
            // Still cooling down when the server has answered.
            actions.SetUseDelay((floor, floor), TimeSpan.FromSeconds(60));
        });
        await RunTicks(5);

        await Client.WaitPost(() =>
        {
            CEntMan.RaisePredictiveEvent(Request(action, target));
            CEntMan.RaisePredictiveEvent(Request(action, target));
        });

        var predicted = false;
        for (var i = 0; i < 15; i++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                var floors = Floors(CEntMan);
                Assert.That(floors.Length, Is.LessThanOrEqualTo(1));
                if (floors.Length == 1 && floors[0].IsClientSide())
                {
                    var component = CEntMan.GetComponent<ActionComponent>(CEntMan.GetEntity(action));
                    Assert.That(CEntMan.System<SharedActionsSystem>().IsCooldownActive(component), Is.True);
                    predicted = true;
                }
            });
        }

        Assert.That(predicted, Is.True, "Expected a local floor before server reconciliation.");
        NetEntity authoritative = default;
        await Server.WaitAssertion(() => authoritative = Floors(SEntMan).Single());
        await Client.WaitAssertion(() => Assert.That(Floors(CEntMan).Single(), Is.EqualTo(authoritative)));
    }
}

[TestOf(typeof(KsSharedFloodFormSystem))]
public sealed class KsFloodOverseerTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodOverseer";

    private Task RequestView()
        => RequestAction(action => action is KsFloodViewActionEvent);

    [Test]
    public async Task ViewNeedsCarpetAndReturnsControlWhenItBurns()
    {
        await RequestView();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer).Viewing, Is.False));

        await RequestAction(action => action is KsFloodBuildActionEvent { Prototype.Id: "KsFloodCarpet" });
        await RequestView();
        EntityUid eye = default;
        await Server.WaitAssertion(() =>
        {
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            Assert.That(overseerComponent.Viewing, Is.True);
            eye = overseerComponent.View!.Value;
            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).Target, Is.EqualTo(eye));
            Assert.That(SEntMan.GetComponent<RelayInputMoverComponent>(SPlayer).RelayEntity, Is.EqualTo(eye));
            var query = SEntMan.EntityQueryEnumerator<KsFloodCarpetComponent>();
            while (query.MoveNext(out var uid, out _))
                SEntMan.QueueDeleteEntity(uid);
        });

        await RunTicks(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<Content.Server._KS14.Flood.Overseer.KsFloodViewSystem>().IsIdle(eye), Is.True);
            Assert.That(SEntMan.GetComponent<EyeComponent>(SPlayer).Target, Is.Null);
            Assert.That(SEntMan.HasComponent<RelayInputMoverComponent>(SPlayer), Is.False);
        });
    }

    [Test]
    public async Task HivePanelOpensOnBothPeers()
    {
        await RequestAction(action => action is KsFloodHiveActionEvent);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().IsUiOpen(SPlayer, KsFloodUiKey.Hive, SPlayer), Is.True));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().IsUiOpen(CPlayer, KsFloodUiKey.Hive, CPlayer), Is.True));
    }
}

[TestOf(typeof(KsSharedFloodFormSystem))]
public sealed class KsFloodScoutTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsTestFloodPinnedScout";

    // A scout that stays one for the whole test, and moves a fraction of a tile in a tick.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodScout
  id: KsTestFloodPinnedScout
  components:
  - type: KsFloodView
    carpetOnly: false
    speed: 6
    walkSpeed: 3
  - type: KsFloodScout
    placeTime: 300
    placeWarningTime: 60
";

    private readonly EntProtoId _scoutPrototype = "KsTestFloodPinnedScout";

    [Test]
    public async Task ClientStepsOnlyItsOwnView()
    {
        NetEntity other = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var gridUid = MapData.Grid.Owner;
            var centre = mapSystem.TileIndicesFor(gridUid, MapData.Grid.Comp, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = -1; x <= 1; x++)
            for (var y = -1; y <= 1; y++)
                mapSystem.SetTile(gridUid, MapData.Grid.Comp, centre + new Vector2i(x, y), MapData.Tile.Tile);
            other = SEntMan.GetNetEntity(SEntMan.SpawnEntity(_scoutPrototype, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates));
        });
        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var ownUid = ClientSession!.AttachedEntity!.Value;
            var otherUid = CEntMan.GetEntity(other);
            var ownStart = CEntMan.GetComponent<TransformComponent>(ownUid).LocalPosition;
            var otherStart = CEntMan.GetComponent<TransformComponent>(otherUid).LocalPosition;
            foreach (var uid in new[] { ownUid, otherUid })
                CEntMan.GetComponent<InputMoverComponent>(uid).HeldMoveButtons = MoveButtons.Right;

            CEntMan.System<Content.Client._KS14.Flood.Overseer.KsFloodViewSystem>()
                .Update((float)CTiming.TickPeriod.TotalSeconds);

            Assert.That(CEntMan.GetComponent<TransformComponent>(ownUid).LocalPosition, Is.Not.EqualTo(ownStart));
            Assert.That(CEntMan.GetComponent<TransformComponent>(otherUid).LocalPosition, Is.EqualTo(otherStart),
                "A client must not step another player's view.");
        });
    }

    [Test]
    public async Task ViewMovesFreelyAndATapWithinOneTickMoves()
    {
        Vector2 start = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformComponent = SEntMan.GetComponent<TransformComponent>(SPlayer);
            var centre = mapSystem.TileIndicesFor(MapData.Grid.Owner, MapData.Grid.Comp, transformComponent.Coordinates);
            for (var x = 0; x <= 4; x++)
                mapSystem.SetTile(MapData.Grid.Owner, MapData.Grid.Comp, centre + new Vector2i(x, 0), MapData.Tile.Tile);
            start = mapSystem.GridTileToLocal(MapData.Grid.Owner, MapData.Grid.Comp, centre).Position;
        });
        await RunTicks(10);

        await SetKey(EngineKeyFunctions.MoveRight, BoundKeyState.Down);
        await RunTicks(1);
        await SetKey(EngineKeyFunctions.MoveRight, BoundKeyState.Up);
        await RunTicks(20);

        float moved = default;
        await Server.WaitAssertion(() =>
        {
            moved = SEntMan.GetComponent<TransformComponent>(SPlayer).LocalPosition.X - start.X;
            Assert.That(moved, Is.GreaterThan(0f).And.LessThan(0.9f), "A tap should move the view less than a tile.");
        });
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<TransformComponent>(CPlayer).LocalPosition.X, Is.EqualTo(start.X + moved).Within(0.01f)));
    }

    [Test]
    public async Task PlacementRequiresAStationAndTransfersTheScout()
    {
        var useDelay = TimeSpan.FromSeconds(1);
        await Server.WaitPost(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(ServerSession.UserId), SPlayer);

            var actions = SEntMan.System<SharedActionsSystem>();
            var place = actions.GetActions(SPlayer).Single(a => actions.GetEvent(a.Owner) is KsFloodPlaceActionEvent);
            actions.SetUseDelay((place, place), useDelay);
        });
        await RunTicks(5);

        await RequestAction(action => action is KsFloodPlaceActionEvent);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(SPlayer));
            SEntMan.AddComponent<StationMemberComponent>(MapData.GridCoords.EntityId).Station = MapData.MapUid;
            KsSpawnTestRoom.SetBreathable(SEntMan, MapData.MapUid, MapData.Grid);
        });

        // The refused attempt delays the next one.
        await RunSeconds((float)useDelay.TotalSeconds + 0.5f);

        await RequestAction(action => action is KsFloodPlaceActionEvent);
        NetEntity leader = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(SPlayer), Is.False);
            var body = ServerSession.AttachedEntity!.Value;
            Assert.That(SEntMan.GetComponent<KsFloodFormComponent>(body).Form, Is.EqualTo(KsFloodFormKind.Overseer));
            leader = SEntMan.GetNetEntity(body);
            var query = SEntMan.EntityQueryEnumerator<KsFloodCarpetComponent>();
            Assert.That(query.MoveNext(out _, out _), Is.True);
        });
        await Client.WaitAssertion(() =>
            Assert.That(ClientSession.AttachedEntity, Is.EqualTo(CEntMan.GetEntity(leader))));
    }
}

[TestOf(typeof(KsSharedFloodViewSystem))]
public sealed class KsFloodIdleViewTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId View = "KsFloodView";

    [Test]
    public async Task OtherFormsAreNotShownAnIdleView()
    {
        NetEntity idle = default;
        NetEntity used = default;
        await Server.WaitPost(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            var overseerUid = SEntMan.SpawnAtPosition(Overseer, position);
            idle = SEntMan.GetNetEntity(SEntMan.GetComponent<KsFloodOverseerComponent>(overseerUid).View!.Value);
            used = SEntMan.GetNetEntity(SEntMan.SpawnAtPosition(View, position));
        });
        await RunTicks(10);

        // Losing any networked component sends the client the list of those it may know of, and the overseer's own is
        // not on it. The same happens to an overseer that the client is sent in full, such as after joining late.
        await Server.WaitPost(() =>
        {
            var overseerUid = SEntMan.GetComponent<TransformComponent>(SEntMan.GetEntity(idle)).ParentUid;
            Assert.That(SEntMan.RemoveComponent<CombatModeComponent>(overseerUid), Is.True);
        });
        await RunTicks(10);

        await Client.WaitAssertion(() =>
        {
            var overlay = Client.ResolveDependency<Robust.Client.Graphics.IOverlayManager>()
                .GetOverlay<Content.Client._KS14.Flood.Overseer.KsFloodOrderOverlay>();
            Assert.That(overlay.MarksView(CEntMan.GetEntity(used)), Is.True);
            Assert.That(overlay.MarksView(CEntMan.GetEntity(idle)), Is.False);
        });
    }
}

[TestOf(typeof(KsSharedFloodFormSystem))]
public sealed class KsFloodSilencePrivacyTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    [Test]
    public async Task OnlyThePlayerOfAFormLearnsThatItIsSilenced()
    {
        EntityUid other = default;
        NetEntity networkOther = default;
        await Server.WaitAssertion(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            other = SEntMan.SpawnAtPosition("KsFloodConstructor", position);
            networkOther = SEntMan.GetNetEntity(other);
            var forms = SEntMan.System<Content.Server._KS14.Flood.Forms.KsFloodFormSystem>();
            // The hive restores silenced forms at its next update unless it is recovering.
            var hiveSystem = SEntMan.System<Content.Server._KS14.Flood.Hive.KsFloodHiveSystem>();
#pragma warning disable RA0002 // The hive has a fixed prototype.
            hiveSystem.EnsureHive().Comp.RecoveryTime = TimeSpan.FromMinutes(1);
#pragma warning restore RA0002
            hiveSystem.StartRecovery();
            forms.SetSilenced((SPlayer, SEntMan.GetComponent<KsFloodFormComponent>(SPlayer)), true);
            forms.SetSilenced((other, SEntMan.GetComponent<KsFloodFormComponent>(other)), true);
        });

        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<KsFloodFormComponent>(CPlayer).Silenced, Is.True);
            Assert.That(CEntMan.GetComponent<KsFloodFormComponent>(CEntMan.GetEntity(networkOther)).Silenced, Is.False,
                "another form's state was sent");
        });
    }
}

[TestOf(typeof(KsSharedFloodFormSystem))]
public sealed class KsFloodHostPredictionTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "MobHuman";

    // In reach from where it is spawned, and too gentle and slow a biter to bring its host down.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodInfector
  id: KsTestFloodPinnedInfector
  components:
  - type: MeleeWeapon
    range: 1.5
  - type: KsFloodInfector
    latchRange: 1.5
    biteInterval: 60
    biteDamage:
      types:
        Blunt: 1
";

    private readonly EntProtoId _infectorPrototype = "KsTestFloodPinnedInfector";

    [Test]
    public async Task ResistInputReconcilesTheLatchOnBothPeers()
    {
        EntityUid infector = default;
        NetEntity networkInfector = default;
        await Server.WaitAssertion(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            infector = SEntMan.SpawnAtPosition(_infectorPrototype, position.Offset(new Vector2(0.4f, 0f)));
            networkInfector = SEntMan.GetNetEntity(infector);
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(infector, true);
            var weapon = SEntMan.GetComponent<MeleeWeaponComponent>(infector);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                infector, infector, weapon, SPlayer), Is.True);
            Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatchedTo(infector, SPlayer), Is.True);
        });

        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<KsFloodHostComponent>(CPlayer), Is.True);
            Assert.That(CEntMan.System<KsFloodLatchSystem>().IsLatchedTo(CEntMan.GetEntity(networkInfector), CPlayer), Is.True);
        });

        await RequestAction(action => action is KsFloodResistActionEvent);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodHostComponent>(SPlayer), Is.False);
            Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatched(infector), Is.False);
            Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(infector).Host, Is.Null);
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<KsFloodHostComponent>(CPlayer), Is.False);
            Assert.That(CEntMan.System<KsFloodLatchSystem>().IsLatched(CEntMan.GetEntity(networkInfector)), Is.False);
            var actions = CEntMan.System<SharedActionsSystem>();
            Assert.That(actions.GetActions(CPlayer).Any(a => actions.GetEvent(a.Owner) is KsFloodResistActionEvent), Is.False);
        });
    }
}
