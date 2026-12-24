#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Pointing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Where a view may move. The views here have no player: their held buttons are set directly.
/// </summary>
[TestOf(typeof(KsSharedFloodViewSystem))]
public sealed class KsFloodViewMovementTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsFloodOverseer";

    private const string View = "KsTestFloodView";
    private const string FastView = "KsTestFloodFastView";
    private const string Carpet = "KsTestFloodViewCarpet";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: KsFloodView
  id: {View}
  components:
  - type: KsFloodView
    speed: 10 # crosses any patch here well within the wait, in steps shorter than a tile
    walkSpeed: 5
    edgeMargin: 0.05
    carpetOnly: true

- type: entity
  parent: KsFloodView
  id: {FastView}
  components:
  - type: KsFloodView
    speed: 60 # two tiles a tick, which would land on the far patch
    edgeMargin: 0.05
    carpetOnly: true

# Carpet spreading during a test would fill the gap that it lays out.
- type: entity
  parent: KsFloodCarpet
  id: {Carpet}
  components:
  - type: KsFloodCarpet
    minSpreadInterval: 1000
    maxSpreadInterval: 1000
";

    private readonly EntProtoId _viewPrototype = View;
    private readonly EntProtoId _fastViewPrototype = FastView;
    private readonly EntProtoId _carpetPrototype = Carpet;
    private readonly EntProtoId _infectorPrototype = "KsFloodInfector";

    private readonly EntProtoId _humanPrototype = "MobHuman";
    private readonly ProtoId<SoundCollectionPrototype> _orderSounds = "KsFloodOrder";

    private Vector2i _origin;

    private EntityCoordinates Centre(Vector2i offset)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(MapData.Grid.Owner, MapData.Grid.Comp, _origin + offset);

    private async Task PlaceCarpet(params Vector2i[] offsets)
    {
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            _origin = mapSystem.TileIndicesFor(MapData.Grid.Owner, MapData.Grid.Comp,
                SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = -1; x <= 3; x++)
            for (var y = -1; y <= 3; y++)
                mapSystem.SetTile(MapData.Grid.Owner, MapData.Grid.Comp, _origin + new Vector2i(x, y), MapData.Tile.Tile);
            foreach (var offset in offsets)
                SEntMan.SpawnAtPosition(_carpetPrototype, Centre(offset));
        });
        await RunTicks(10);
    }

    /// <summary>
    /// Holds buttons on a new view at the origin, and returns where it got to, in tiles from the origin's corner.
    /// </summary>
    private async Task<Vector2> Hold(EntProtoId prototype, MoveButtons buttons)
    {
        EntityUid viewUid = default;
        await Server.WaitPost(() =>
        {
            viewUid = SEntMan.SpawnAtPosition(prototype, Centre(Vector2i.Zero));
            SEntMan.GetComponent<InputMoverComponent>(viewUid).HeldMoveButtons = buttons;
        });
        await RunTicks(60);

        Vector2 result = default;
        await Server.WaitAssertion(() =>
            result = SEntMan.GetComponent<TransformComponent>(viewUid).LocalPosition - (Vector2)_origin);
        return result;
    }

    [Test]
    public async Task StopsInsideTheEdgeOfTheCarpet()
    {
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(1, 0));
        var position = await Hold(_viewPrototype, MoveButtons.Right);
        Assert.That(position.X, Is.GreaterThan(1.5f).And.LessThan(2f));
        Assert.That(position.Y, Is.EqualTo(0.5f).Within(0.001f));
    }

    [Test]
    public async Task DoesNotCrossACorner()
    {
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(1, 1));
        var position = await Hold(_viewPrototype, MoveButtons.Right | MoveButtons.Up);
        Assert.That(position.X, Is.LessThan(1f));
        Assert.That(position.Y, Is.LessThan(1f));
    }

    [Test]
    public async Task SlidesAlongAnEdge()
    {
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(0, 1), new Vector2i(0, 2));
        var position = await Hold(_viewPrototype, MoveButtons.Right | MoveButtons.Up);
        Assert.That(position.X, Is.LessThan(1f));
        Assert.That(position.Y, Is.GreaterThan(2.5f));
    }

    [Test]
    public async Task NoSpeedSkipsAGap()
    {
        Assert.That(60f / Server.Timing.TickRate, Is.EqualTo(2f), "precondition: one step spans the gap");
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(2, 0));
        var position = await Hold(_fastViewPrototype, MoveButtons.Right);
        Assert.That(position.X, Is.LessThan(1f));
    }

    [Test]
    public async Task PointedOrderIsHeardAtTheView()
    {
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(1, 0));
        await RequestAction(ev => ev is KsFloodViewActionEvent);

        await Server.WaitAssertion(() =>
        {
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            var viewUid = overseerComponent.View!.Value;
            var files = Server.ProtoMan.Index(_orderSounds).PickFiles.Select(file => file.ToString()).ToHashSet();
            var targetUid = SEntMan.SpawnAtPosition(_humanPrototype, Centre(new Vector2i(2, 0)));
            var sources = new List<EntityUid>();
            var ev = new AfterPointedAtEvent(targetUid);
            SEntMan.EventBus.RaiseLocalEvent(SPlayer, ref ev);

            var query = SEntMan.AllEntityQueryEnumerator<AudioComponent, TransformComponent>();
            while (query.MoveNext(out _, out var audioComponent, out var transformComponent))
            {
                if (files.Contains(audioComponent.FileName))
                    sources.Add(transformComponent.ParentUid);
            }

            Assert.That(sources, Has.Member(viewUid), "An order pointed out through the view is not heard there.");
            Assert.That(sources, Has.No.Member(SPlayer), "The order was played at the body left behind.");
        });
    }

    [Test]
    public async Task SpawnThroughAViewIsAtItsTileCentre()
    {
        await PlaceCarpet(new Vector2i(0, 0), new Vector2i(1, 0));
        await RequestAction(ev => ev is KsFloodViewActionEvent);

        NetEntity action = default;
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // Room for the new infector.
            SEntMan.System<Content.Server._KS14.Flood.Hive.KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = 30;
#pragma warning restore RA0002
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            var viewUid = overseerComponent.View!.Value;
            SEntMan.System<SharedTransformSystem>().SetLocalPosition(viewUid,
                SEntMan.GetComponent<TransformComponent>(viewUid).LocalPosition + new Vector2(0.3f, 0.2f));
            var actions = SEntMan.System<Content.Shared.Actions.SharedActionsSystem>();
            action = SEntMan.GetNetEntity(actions.GetActions(SPlayer).First(a =>
                actions.GetEvent(a.Owner) is KsFloodSpawnActionEvent spawn && spawn.Prototype == _infectorPrototype).Owner);
        });
        await RunTicks(5);
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(Request(action, null)));

        Vector2? spawned = null;
        for (var i = 0; i < 15 && spawned == null; i++)
        {
            await RunTicks(1);
            await Server.WaitPost(() =>
            {
                var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent, TransformComponent>();
                while (query.MoveNext(out _, out var formComponent, out var transformComponent))
                {
                    if (formComponent.Form == KsFloodFormKind.Infector)
                        spawned = transformComponent.LocalPosition;
                }
            });
        }

        Assert.That(spawned, Is.Not.Null);
        var centre = (Vector2)_origin + new Vector2(0.5f, 0.5f);
        Assert.That((spawned!.Value - centre).Length(), Is.LessThan(0.05f));
    }
}
