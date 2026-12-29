using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.VentCrawling;
using Content.Server.Atmos.Piping.Binary.EntitySystems;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Actions;
using Content.Shared._KS14.VentCrawling;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NodeContainer;
using Content.Shared.Tools.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.VentCrawling;

/// <summary>
/// Climbing into the pipes, travelling through them and coming out, by a mob that has nothing to do with the Flood.
/// </summary>
[TestFixture]
[TestOf(typeof(KsVentCrawlingSystem))]
public sealed class KsVentCrawlingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobMouse
  id: KsVentTestCrawler
  components:
  - type: KsVentCrawler
    enterTime: 0.2
    leaveTime: 0.2
    speed: 4
    enterRange: 1.5
    leaveSound:
      collection: KsVentScuttle
";

    private readonly EntProtoId _crawler = "KsVentTestCrawler";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Ghost = "MobObserver";
    private static readonly EntProtoId Vent = "GasVentPump";
    private static readonly EntProtoId Pipe = "GasPipeStraight";
    private static readonly EntProtoId Junction = "GasPipeFourway";
    private static readonly EntProtoId Valve = "GasValve";
    private static readonly EntProtoId Wall = "WallSolid";

    /// <summary>
    /// How many tiles the entry is above the junction.
    /// </summary>
    private const int RunLength = 9;

    private EntityUid _crawlerUid;
    private EntityUid _entryUid;
    private EntityUid _exitUid;
    private EntityUid _otherExitUid;
    private EntityUid _middleUid;
    private EntityUid _gridUid;
    private EntityCoordinates _start;
    private EntityCoordinates _destination;

    private KsVentCrawlingSystem Crawling => SEntMan.System<KsVentCrawlingSystem>();
    private KsVentCrawlingComponent Route => SEntMan.GetComponent<KsVentCrawlingComponent>(_crawlerUid);
    private KsVentMapComponent VentMap => SEntMan.GetComponent<KsVentMapComponent>(_crawlerUid);

    /// <summary>
    /// A crawler beside a vent at the top of a long straight pipe, with a junction to two more vents at the bottom.
    /// </summary>
    private async Task SetUpVents(EntProtoId? middle = null)
    {
        var map = await Pair.CreateTestMap();
        _gridUid = map.Grid;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            for (var x = -1; x <= 2; x++)
            {
                for (var y = 0; y <= RunLength + 1; y++)
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            EntityCoordinates At(int x, int y)
                => mapSystem.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            EntityUid Place(EntProtoId prototype, int x, int y, float degrees = 0f)
                => SEntMan.Spawn(prototype, transformSystem.ToMapCoordinates(At(x, y)), rotation: Angle.FromDegrees(degrees));

            // Vents connect to the south at rotation zero.
            _entryUid = Place(Vent, 0, RunLength + 1);
            for (var y = 2; y <= RunLength; y++)
            {
                var uid = Place(y == RunLength / 2 ? middle ?? Pipe : Pipe, 0, y);
                if (y == RunLength / 2)
                    _middleUid = uid;
            }

            Place(Junction, 0, 1);
            _exitUid = Place(Vent, 0, 0, 180f);
            _otherExitUid = Place(Vent, 1, 1, -90f);
            _start = At(1, RunLength + 1);
            _destination = At(0, 0);
            _crawlerUid = SSpawnAtPosition(_crawler, _start);
        });

        // Let the normal node system join the pipes, as with placed station vents.
        await Pair.RunTicksSync(5);
    }

    private async Task Enter()
    {
        await Server.WaitAssertion(() => Assert.That(Crawling.TryEnter(_crawlerUid, _entryUid), Is.True));
        await Pair.RunTicksSync(5);
    }

    private int OutletOf(EntityUid ventUid)
    {
        var tile = SEntMan.GetComponent<TransformComponent>(ventUid).LocalPosition;
        return VentMap.Outlets.FindIndex(outlet => VentMap.Topology.GetPosition(outlet.Vertex).EqualsApprox(tile));
    }

    private bool IsInside(EntityUid uid)
        => SEntMan.System<SharedContainerSystem>().IsEntityInContainer(uid);

    private bool IsAt(EntityCoordinates coordinates)
        => SEntMan.System<SharedTransformSystem>()
            .InRange(SEntMan.GetComponent<TransformComponent>(_crawlerUid).Coordinates, coordinates, 0.2f);

    private async Task RunUntil(Func<bool> condition, string message)
    {
        for (var i = 0; i < 60; i++)
        {
            var met = false;
            await Server.WaitPost(() => met = condition());
            if (met)
                return;

            await Pair.RunTicksSync(5);
        }

        Assert.Fail(message);
    }

    private bool IsResting()
    {
        Crawling.GetLocation((_crawlerUid, Route, VentMap), out var resting);
        return resting;
    }

    private async Task Travel(EntityUid ventUid)
    {
        await Server.WaitAssertion(() => Assert.That(Crawling.TryTravel(_crawlerUid, OutletOf(ventUid)), Is.True));
        await RunUntil(IsResting, "never arrived");
    }

    [Test]
    public async Task ACrawlerClimbsInTravelsAndClimbsOut()
    {
        await SetUpVents();
        await Server.WaitAssertion(() => Assert.That(Crawling.TryStartEntering(_crawlerUid, _entryUid), Is.True));
        await RunUntil(() => IsInside(_crawlerUid), "never climbed in");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid)), Is.True);
            Assert.That(Crawling.TryStartLeaving(_crawlerUid), Is.False, "climbed out while moving");
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(IsResting(), Is.False, "arrived at once"));

        await RunUntil(IsResting, "never arrived");
        await Server.WaitAssertion(() => Assert.That(Crawling.TryStartLeaving(_crawlerUid), Is.True));
        await RunUntil(() => !IsInside(_crawlerUid), "never climbed out");
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsAt(_destination), Is.True);
            Assert.That(SEntMan.HasComponent<KsVentCrawlingComponent>(_crawlerUid), Is.False);
            Assert.That(SEntMan.EntityQuery<KsVentHolderComponent>(), Is.Empty, "the holder was left behind");
        });
    }

    [Test]
    public async Task StraightRunsBecomeOneEdge()
    {
        await SetUpVents();
        await Enter();
        await Server.WaitAssertion(() =>
        {
            Assert.That(VentMap.Outlets, Has.Count.EqualTo(3));
            Assert.That(VentMap.Topology.Vertices, Has.Length.EqualTo(4), "three vents and a junction");
            Assert.That(VentMap.Topology.Edges.Select(edge => edge.Length), Is.EquivalentTo(new[] { (float)RunLength, 1f, 1f }));
        });
    }

    [Test]
    public async Task OnlyAnOpenValveLeadsOn()
    {
        await SetUpVents(Valve);
        await Server.WaitAssertion(() =>
        {
            var valveComponent = SEntMan.GetComponent<GasValveComponent>(_middleUid);
            SEntMan.System<GasValveSystem>().Set(_middleUid, valveComponent, false);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Crawling.TryEnter(_crawlerUid, _entryUid), Is.False, "went into a dead end");
            SEntMan.System<GasValveSystem>().Set(_middleUid, SEntMan.GetComponent<GasValveComponent>(_middleUid), true);
        });
        await Pair.RunTicksSync(5);
        await Enter();
        await Travel(_exitUid);
    }

    [Test]
    public async Task ChoosingAnOutletIsPredicted()
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        await Pair.RunTicksSync(10);

        var clientUid = ToClientUid(_crawlerUid);
        var outlet = 0;
        await Server.WaitPost(() => outlet = OutletOf(_exitUid));
        var predictedStart = TimeSpan.Zero;
        await Client.WaitAssertion(() =>
        {
            var map = CEntMan.GetComponent<KsVentMapComponent>(clientUid);
            CEntMan.RaisePredictiveEvent(new KsVentChooseOutletEvent(map.Revision, outlet));
            var route = CEntMan.GetComponent<KsVentCrawlingComponent>(clientUid);
            Assert.That(route.Path, Is.Not.Empty, "the client waits for the server");
            predictedStart = route.PathStart;
        });
        await Server.WaitAssertion(() => Assert.That(Route.Path, Is.Empty, "precondition: the server has not heard yet"));

        await Pair.RunTicksSync(Server.Timing.TickRate / 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Route.PathStart, Is.EqualTo(predictedStart), "the server set off at another time");
            Assert.That(IsResting(), Is.False, "precondition: still on the way");
        });
        await Client.WaitAssertion(() =>
        {
            var route = CEntMan.GetComponent<KsVentCrawlingComponent>(clientUid);
            Assert.That(route.Path, Is.EqualTo(Route.Path));
            var holder = CEntMan.GetComponent<TransformComponent>(CEntMan.GetComponent<TransformComponent>(clientUid).ParentUid);
            Assert.That(holder.LocalPosition.Y, Is.LessThan(RunLength), "the client does not move");
        });
    }

    [Test]
    public async Task ClimbingOutIsHeardWithoutWaitingForTheServer()
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        await Travel(_exitUid);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var before = CEntMan.Count<AudioComponent>();
            CEntMan.RaisePredictiveEvent(new KsVentLeaveEvent());
            Assert.That(CEntMan.Count<AudioComponent>(), Is.EqualTo(before + 1), "the client waits for the server");
        });
    }

    [Test]
    public async Task StoppingLeavesThemWhereTheyAre()
    {
        await SetUpVents();
        await Enter();
        await Server.WaitPost(() => Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid)));
        await Pair.RunTicksSync(20);
        await Server.WaitAssertion(() =>
        {
            Crawling.Stop(_crawlerUid);
            var location = Crawling.GetLocation((_crawlerUid, Route, VentMap), out var resting);
            Assert.That(resting, Is.True);
            Assert.That(Enumerable.Range(0, 4).Any(vertex => VentMap.Topology.IsAt(location, vertex)), Is.False,
                "ran on to the next junction");
        });
        await Travel(_otherExitUid);
    }

    [Test]
    public async Task BadRequestsAreRefused()
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        var revision = 0;
        await Server.WaitPost(() => revision = VentMap.Revision);
        await Client.WaitPost(() =>
        {
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsVentChooseOutletEvent(revision - 1, 1));
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsVentChooseOutletEvent(revision, -1));
            CEntMan.EntityNetManager.SendSystemNetworkMessage(new KsVentChooseOutletEvent(revision, int.MaxValue));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(Route.Destination, Is.Null));
    }

    [Test]
    public async Task OnlyGhostsAreSentTheHolderAndNobodyTheMap()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, SSpawnAtPosition(Human, _start)));
        await Pair.RunTicksSync(5);
        await Enter();
        var holderNetEntity = NetEntity.Invalid;
        await Server.WaitPost(() =>
            holderNetEntity = SEntMan.GetNetEntity(SEntMan.GetComponent<TransformComponent>(_crawlerUid).ParentUid));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.TryGetEntity(holderNetEntity, out _), Is.False, "a bystander is sent the holder"));

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, SSpawnAtPosition(Ghost, _start)));
        await Pair.RunTicksSync(10);
        var crawlerNetEntity = SEntMan.GetNetEntity(_crawlerUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(holderNetEntity, out _), Is.True, "a ghost is not sent the holder");
            Assert.That(CEntMan.HasComponent<KsVentMapComponent>(CEntMan.GetEntity(crawlerNetEntity)), Is.False,
                "somebody else is sent the map");
        });
    }

    /// <summary>
    /// Stands in for the game's viewport, which a headless client has none of.
    /// </summary>
    private sealed class FakeViewport : Control, IViewportControl
    {
        public Matrix3x2 WorldToScreenMatrix;

        IClydeWindow IViewportControl.Window => null;
        public MapCoordinates ScreenToMap(Vector2 coords) => MapCoordinates.Nullspace;
        public MapCoordinates PixelToMap(Vector2 point) => MapCoordinates.Nullspace;
        public Vector2 WorldToScreen(Vector2 map) => Vector2.Transform(map, WorldToScreenMatrix);
        public Matrix3x2 GetWorldToScreenMatrix() => WorldToScreenMatrix;
        public Matrix3x2 GetLocalToScreenMatrix() => Matrix3x2.Identity;
    }

    /// <summary>
    /// Clicking their own dot stops them. A replayed click does nothing, as it may no longer be over what was clicked.
    /// </summary>
    [Test]
    public async Task ClickingTheirOwnDotStopsThem([Values] bool replayed)
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        await Server.WaitPost(() => Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid)));
        await Pair.RunTicksSync(Server.Timing.TickRate);

        var clientUid = ToClientUid(_crawlerUid);
        await Client.WaitAssertion(() =>
        {
            var crawlingSystem = CEntMan.System<Content.Client._KS14.VentCrawling.KsVentCrawlingSystem>();
            Assert.That(crawlingSystem.TryGetLocalCrawler(out var entity), Is.True);
            crawlingSystem.GetLocation(entity, out var resting);
            Assert.That(resting, Is.False, "precondition: still on the way");

            var viewport = new FakeViewport { SetSize = new Vector2(1000, 1000) };
            viewport.Measure(viewport.SetSize);
            viewport.Arrange(UIBox2.FromDimensions(Vector2.Zero, viewport.SetSize));
            var transform = CEntMan.GetComponent<TransformComponent>(clientUid);
            var centre = CEntMan.System<SharedTransformSystem>().GetWorldPosition(transform);
            // Where the dot was a moment ago, which is where somebody who aims at it clicks.
            var now = Client.ResolveDependency<IGameTiming>().CurTime;
            var seen = entity.Comp2.Topology.GetPosition(crawlingSystem.GetLocation(entity,
                now - Content.Client._KS14.VentCrawling.KsVentCrawlingSystem.AimLag * 2 / 3, out _));
            var moved = Vector2.Distance(seen, entity.Comp2.Topology.GetPosition(crawlingSystem.GetLocation(entity, now, out _)));
            Assert.That(moved, Is.GreaterThan(0f), "precondition: the dot moved within the aim lag");

            // Zoomed so that the click is well off where the dot is now, and only allowing for the lag can take it.
            var radius = Content.Client._KS14.VentCrawling.KsVentCrawlingSystem.PickRadius * viewport.UIScale;
            viewport.WorldToScreenMatrix = Matrix3x2.CreateTranslation(-centre) * Matrix3x2.CreateScale(2f * radius / moved) *
                                           Matrix3x2.CreateTranslation(500f, 500f);
            var cursor = Vector2.Transform(seen, crawlingSystem.GetGridToScreen(entity, viewport));

            var eyeManager = Client.ResolveDependency<IEyeManager>();
            var previous = eyeManager.MainViewport;
            eyeManager.MainViewport = viewport;
            try
            {
                var inputSystem = CEntMan.System<InputSystem>();
                var message = new ClientFullInputCmdMessage(Client.ResolveDependency<IGameTiming>().CurTick,
                    0,
                    Client.ResolveDependency<IInputManager>().NetworkBindMap.KeyFunctionID(EngineKeyFunctions.Use),
                    transform.Coordinates,
                    new ScreenCoordinates(cursor, default),
                    BoundKeyState.Down,
                    EntityUid.Invalid);

                if (replayed)
                    inputSystem.PredictInputCommand(message);
                else
                    inputSystem.HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                        EngineKeyFunctions.Use, message);
            }
            finally
            {
                eyeManager.MainViewport = previous;
            }

            crawlingSystem.GetLocation(entity, out resting);
            Assert.That(resting, Is.EqualTo(!replayed), replayed ? "a replayed click was acted on" : "did not stop");
        });

        await Pair.RunTicksSync(15);
        if (!replayed)
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(Route.Destination, Is.Null, "the server did not hear of it");
                Assert.That(IsResting(), Is.True);
            });
        }
    }

    [Test]
    public async Task TheOutletTheyAreAtSaysThatClickingClimbsOut()
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        await Client.WaitAssertion(() =>
        {
            var crawlingSystem = CEntMan.System<Content.Client._KS14.VentCrawling.KsVentCrawlingSystem>();
            Assert.That(crawlingSystem.TryGetLocalCrawler(out var entity), Is.True);
            Assert.That(crawlingSystem.TryGetOutletHere(entity, out var here), Is.True);
            for (var outlet = 0; outlet < entity.Comp2.Outlets.Count; outlet++)
            {
                Assert.That(crawlingSystem.GetOutletLabel(entity, outlet).Id,
                    Is.EqualTo(outlet == here ? "ks-vent-outlet-here" : "ks-vent-outlet"));
            }
        });
    }

    [Test]
    public async Task TheirOwnPlayerIsSentTheWayOutAndNobodyElse()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Pair.RunTicksSync(5);
        await Enter();
        var otherUid = EntityUid.Invalid;
        await Server.WaitPost(() => otherUid = SSpawnAtPosition(_crawler, _start));
        await Server.WaitAssertion(() => Assert.That(Crawling.TryEnter(otherUid, _entryUid), Is.True));
        await Pair.RunTicksSync(10);

        var actionNetEntity = NetEntity.Invalid;
        var otherNetEntity = NetEntity.Invalid;
        var otherHolderNetEntity = NetEntity.Invalid;
        await Server.WaitAssertion(() =>
        {
            var actionUid = SEntMan.GetComponent<KsVentTravellerComponent>(_crawlerUid).LeaveActionUid;
            Assert.That(actionUid, Is.Not.Null);
            actionNetEntity = SEntMan.GetNetEntity(actionUid!.Value);
            otherNetEntity = SEntMan.GetNetEntity(otherUid);
            otherHolderNetEntity = SEntMan.GetNetEntity(SEntMan.GetComponent<TransformComponent>(otherUid).ParentUid);
        });
        await Client.WaitAssertion(() =>
        {
            var actionsSystem = CEntMan.System<SharedActionsSystem>();
            var actions = actionsSystem.GetActions(ToClientUid(_crawlerUid)).Select(action => CEntMan.GetNetEntity(action));
            Assert.That(actions, Does.Contain(actionNetEntity), "the player is not sent the action to climb out");
            Assert.That(CEntMan.TryGetEntity(otherHolderNetEntity, out _), Is.False, "sent the holder of somebody else");
            Assert.That(CEntMan.TryGetEntity(otherNetEntity, out var otherClientUid) &&
                        (CEntMan.GetComponent<MetaDataComponent>(otherClientUid!.Value).Flags & MetaDataFlags.Detached) == 0,
                Is.False, "sent somebody else in the pipes");
        });
    }

    [Test]
    public async Task AWeldedOutletKeepsThemInsideButNotStuck()
    {
        await SetUpVents();
        await Enter();
        await Server.WaitPost(() =>
        {
            Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid));
            SEntMan.System<WeldableSystem>().SetWeldedState(_exitUid, true);
        });
        await RunUntil(IsResting, "never arrived");
        await Server.WaitAssertion(() => Assert.That(Crawling.TryStartLeaving(_crawlerUid), Is.False));
        await Travel(_otherExitUid);
        await Server.WaitAssertion(() => Assert.That(Crawling.TryStartLeaving(_crawlerUid), Is.True));
        await RunUntil(() => !IsInside(_crawlerUid), "never climbed out");
    }

    [Test]
    public async Task CuttingThePipeAheadStopsThem()
    {
        await SetUpVents();
        await Enter();
        await Server.WaitPost(() =>
        {
            Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid));
            SEntMan.DeleteEntity(_middleUid);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsInside(_crawlerUid), Is.True);
            Assert.That(IsResting(), Is.True, "went on through a cut pipe");
            Assert.That(VentMap.Outlets, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task CuttingTheirOwnPipePutsThemOut()
    {
        await SetUpVents();
        await Enter();
        await Server.WaitPost(() => SEntMan.DeleteEntity(_entryUid));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(AssertOutsideAndIntact);
    }

    public enum Removal
    {
        Death,
        Component,
        Holder,
    }

    [Test]
    public async Task NobodyIsLeftInsideOrDeleted([Values] Removal removal)
    {
        await SetUpVents();
        await Enter();
        await Server.WaitPost(() =>
        {
            switch (removal)
            {
                case Removal.Death:
                    SEntMan.System<MobStateSystem>().ChangeMobState(_crawlerUid, MobState.Dead);
                    break;
                case Removal.Component:
                    SEntMan.RemoveComponent<KsVentCrawlerComponent>(_crawlerUid);
                    break;
                case Removal.Holder:
                    SEntMan.DeleteEntity(SEntMan.GetComponent<TransformComponent>(_crawlerUid).ParentUid);
                    break;
            }
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(AssertOutsideAndIntact);
    }

    private void AssertOutsideAndIntact()
    {
        Assert.That(SEntMan.EntityExists(_crawlerUid), Is.True, "deleted along with the holder");
        Assert.That(IsInside(_crawlerUid), Is.False, "left in the holder");
        Assert.That(SEntMan.HasComponent<KsVentCrawlingComponent>(_crawlerUid), Is.False);
    }

    [Test]
    public async Task ACrawlerWhosePlayerLeftComesOut()
    {
        await SetUpVents();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid));
        await Enter();
        await Server.WaitPost(() =>
        {
            SEntMan.System<WeldableSystem>().SetWeldedState(_entryUid, true);
            Server.PlayerMan.SetAttachedEntity(ServerSession, null);
        });
        await RunUntil(() => !IsInside(_crawlerUid), "stayed in the pipes");
    }

    [Test]
    public async Task ACrawlerWhosePlayerLeavesWhileItClimbsInStaysOut()
    {
        await SetUpVents();
        await Server.WaitAssertion(() =>
        {
            Server.PlayerMan.SetAttachedEntity(ServerSession, _crawlerUid);
            Assert.That(Crawling.TryStartEntering(_crawlerUid, _entryUid), Is.True);
        });
        await Pair.RunTicksSync(2);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession, null));
        await Pair.RunSeconds((float)SEntMan.GetComponent<KsVentCrawlerComponent>(_crawlerUid).EnterTime.TotalSeconds + 1f);
        await Server.WaitAssertion(() => Assert.That(IsInside(_crawlerUid), Is.False));
    }

    [Test]
    public async Task APlayersCrawlerCanBeDeletedInThePipes()
    {
        await SetUpVents();
        // With a mind, which is moved out while the body is being deleted.
        await Server.WaitPost(() =>
        {
            var mindSystem = SEntMan.System<SharedMindSystem>();
            mindSystem.TransferTo(mindSystem.CreateMind(ServerSession.UserId), _crawlerUid);
        });
        await Enter();
        await Server.WaitPost(() => SEntMan.DeleteEntity(_crawlerUid));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(_crawlerUid), Is.False));
    }

    [Test]
    public async Task ARebuiltNetworkKeepsTheChosenOutlet()
    {
        await SetUpVents();
        await Enter();
        var revision = 0;
        await Server.WaitPost(() =>
        {
            revision = VentMap.Revision;
            Crawling.TryTravel(_crawlerUid, OutletOf(_exitUid));
            // A new pipe on the free side of the junction, which has the whole network made again.
            var west = SEntMan.System<SharedMapSystem>()
                .GridTileToLocal(_gridUid, SEntMan.GetComponent<MapGridComponent>(_gridUid), new Vector2i(-1, 1));
            SEntMan.Spawn(Pipe, SEntMan.System<SharedTransformSystem>().ToMapCoordinates(west), rotation: Angle.FromDegrees(90));
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(VentMap.Revision, Is.Not.EqualTo(revision), "precondition: the network was never mapped again");
            Assert.That(Route.Destination, Is.EqualTo(OutletOf(_exitUid)), "forgot where they were going");
            Assert.That(IsResting(), Is.False, "stopped on the way");
        });
        await RunUntil(IsResting, "never arrived");
        await Server.WaitAssertion(() => Assert.That(Crawling.TryGetOutletHere((_crawlerUid, Route, VentMap), out var here) &&
                                                     here == OutletOf(_exitUid), Is.True, "arrived elsewhere"));
    }

    [Test]
    public async Task PipesThatSplitOffTakeThemAlong()
    {
        await SetUpVents();
        await Enter();
        await Travel(_exitUid);
        await Server.WaitPost(() =>
        {
            // Across the long pipe. The junction's end is the smaller half, so that is the one to get a new grid.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(_gridUid);
            var row = new List<(Vector2i, Tile)>();
            for (var x = -1; x <= 2; x++)
                row.Add((new Vector2i(x, RunLength / 2), Tile.Empty));

            mapSystem.SetTiles(_gridUid, gridComponent, row);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var newGridUid = SEntMan.GetComponent<TransformComponent>(_exitUid).GridUid;
            Assert.That(newGridUid, Is.Not.EqualTo(_gridUid), "precondition: the grid did not split");
            Assert.That(IsInside(_crawlerUid), Is.True);
            var holderUid = SEntMan.GetComponent<TransformComponent>(_crawlerUid).ParentUid;
            Assert.That(SEntMan.GetComponent<TransformComponent>(holderUid).ParentUid, Is.EqualTo(newGridUid),
                "left behind on the old grid");
            Assert.That(VentMap.Outlets, Has.Count.EqualTo(2));
            // A new grid has coordinates of its own, so staying put is not free.
            Assert.That(Crawling.TryGetOutletHere((_crawlerUid, Route, VentMap), out var here) && here == OutletOf(_exitUid),
                Is.True, "moved along the pipes by the split");
        });
        await Travel(_otherExitUid);
    }

    [Test]
    public async Task ABlockedTileKeepsThemInUntilThereIsNoChoice()
    {
        await SetUpVents();
        await Enter();
        await Travel(_exitUid);
        var wallUid = EntityUid.Invalid;
        await Server.WaitPost(() => wallUid = SSpawnAtPosition(Wall, _destination));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(Crawling.TryStartLeaving(_crawlerUid), Is.True));
        // Far longer than the climb out.
        await Pair.RunTicksSync(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsInside(_crawlerUid), Is.True, "climbed out into a wall");
            SEntMan.System<MobStateSystem>().ChangeMobState(_crawlerUid, MobState.Dead);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            AssertOutsideAndIntact();
            Assert.That(IsAt(_destination), Is.False, "thrown out into the wall");
            Assert.That(SEntMan.GetComponent<TransformComponent>(_crawlerUid).Coordinates
                .TryDistance(SEntMan, SEntMan.GetComponent<TransformComponent>(wallUid).Coordinates, out var distance) &&
                distance < 1.5f, Is.True, "thrown out far from the outlet");
        });
    }

    [Test]
    public async Task EveryVentPumpHasAnOpening()
    {
        await Server.WaitAssertion(() =>
        {
            var pumps = 0;
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || !prototype.TryGetComponent<GasVentPumpComponent>(out var ventComponent, SEntMan.ComponentFactory))
                    continue;

                pumps++;
                Assert.That(prototype.TryGetComponent<KsVentOpeningComponent>(out var openingComponent, SEntMan.ComponentFactory), Is.True,
                    $"{prototype.ID} cannot be crawled into");
                Assert.That(prototype.TryGetComponent<NodeContainerComponent>(out var nodes, SEntMan.ComponentFactory), Is.True);
                Assert.That(nodes!.Nodes.GetValueOrDefault(openingComponent!.Node), Is.InstanceOf<PipeNode>(), prototype.ID);
                Assert.That(openingComponent.Node, Is.EqualTo(ventComponent!.Inlet), prototype.ID);
            }

            Assert.That(pumps, Is.GreaterThan(0), "precondition: no vent pumps were found");
        });
    }
}
