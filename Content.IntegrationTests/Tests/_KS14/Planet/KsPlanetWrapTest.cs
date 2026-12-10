#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Planet;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     A planet that wraps around: walking off one edge brings you in at the opposite one, and solid things along one
///         edge can be bumped into from across it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPlanetSystem))]
public sealed class KsPlanetWrapTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestWrapMover
  components:
  - type: Physics
    bodyType: KinematicController
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier
  - type: Puller
    needsHands: false
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.25
        density: 10
        hard: true
        layer:
        - MidImpassable
        mask:
        - Impassable

- type: entity
  id: KsTestWrapCrate
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Pullable
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 10
        hard: true
        layer:
        - MidImpassable
        mask:
        - Impassable

- type: entity
  id: KsTestWrapRock
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        density: 100
        hard: true
        layer:
        - Impassable
        - MidImpassable

- type: ksPlanet
  id: KsTestWrapPlanet
  size: 128,128
  baseTile: FloorSnow

- type: ksPlanet
  parent: KsTestWrapPlanet
  id: KsTestFlatPlanet
  wrap: false
";

    /// <summary>
    ///     The test planets run from -64 to 64 on both axes.
    /// </summary>
    private const float Edge = 64f;

    private async Task<(EntityUid Planet, MapId Map, EntityUid Viewer)> PlanetWithViewerAsync(string proto, Vector2 viewerAt)
    {
        var server = Pair.Server;
        var planets = server.System<KsPlanetSystem>();
        EntityUid planet = default, viewer = default;
        var mapId = MapId.Nullspace;

        await server.WaitPost(() =>
        {
            planet = planets.CreatePlanet(proto, seed: 1);
            planets.GetLayout(planet);
            mapId = server.EntMan.GetComponent<TransformComponent>(planet).MapID;

            viewer = server.EntMan.SpawnEntity(null, new MapCoordinates(viewerAt, mapId));
            server.EntMan.EnsureComponent<EyeComponent>(viewer);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewer);
        });

        // Streams in, seams and all, and lets the seams size their sensors.
        await RunSecondsAsync(1f);
        return (planet, mapId, viewer);
    }

    private async Task RunSecondsAsync(float seconds)
    {
        var tickRate = Pair.Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;
        await Pair.RunTicksSync((int) MathF.Ceiling(seconds * tickRate));
    }

    private async Task<EntityUid> WalkAsync(MapId mapId, Vector2 from, Direction direction)
    {
        var server = Pair.Server;
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestWrapMover", new MapCoordinates(from, mapId));
            var mover = new Entity<InputMoverComponent>(mob, server.EntMan.GetComponent<InputMoverComponent>(mob));
            server.EntMan.System<SharedMoverController>().SetVelocityDirection(mover, direction, subTick: 0, enabled: true);
        });

        return mob;
    }

    private Vector2 PositionOf(EntityUid uid) => Pair.Server.System<SharedTransformSystem>().GetWorldPosition(uid);

    /// <summary>
    ///     Walks for up to a few seconds, and returns where the mob was when it first came in at the far edge.
    /// </summary>
    private async Task<Vector2?> WalkUntilWrappedAsync(EntityUid mob, Func<Vector2, bool> wrapped, Func<Vector2, bool> stray)
    {
        for (var step = 0; step < 180; step++)
        {
            await Pair.RunTicksSync(1);
            Vector2? found = null;

            await Pair.Server.WaitAssertion(() =>
            {
                var position = PositionOf(mob);
                Assert.That(stray(position), Is.False, $"the mob walked off the planet, to {position}");

                if (wrapped(position))
                    found = position;
            });

            if (found != null)
                return found;
        }

        return null;
    }

    [TestCase(Direction.South)]
    [TestCase(Direction.East)]
    public async Task WalkingOffAnEdgeComesInAtTheOpposite(Direction direction)
    {
        var south = direction == Direction.South;
        var start = south ? new Vector2(0.5f, -Edge + 2f) : new Vector2(Edge - 2f, 0.5f);
        var (_, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", start);
        var mob = await WalkAsync(mapId, start, direction);

        var arrived = await WalkUntilWrappedAsync(mob,
            p => south ? p.Y > Edge - 2f : p.X < -Edge + 2f,
            p => south ? p.Y < -Edge - 1f : p.X > Edge + 1f);

        Assert.That(arrived, Is.Not.Null, "the mob never came in at the opposite edge");
        Assert.That(south ? arrived!.Value.X : arrived!.Value.Y, Is.EqualTo(0.5f).Within(0.1f), "it kept its place along the edge");

        // Through a seam it comes in right at the edge, a step's walk inside. Put back for straying past the edge, it
        // would come in half a tile further in or more.
        var depth = south ? Edge - arrived.Value.Y : arrived.Value.X + Edge;
        Assert.That(depth, Is.LessThan(0.4f), "it crossed through a seam, not by straying past the edge");
    }

    [Test]
    public async Task APullComesThroughWithItsPuller()
    {
        var server = Pair.Server;
        var start = new Vector2(0.5f, -Edge + 3f);
        var (_, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", start);
        EntityUid crate = default;

        await server.WaitPost(() => crate = server.EntMan.SpawnEntity("KsTestWrapCrate", new MapCoordinates(start + new Vector2(0f, 1f), mapId)));
        var mob = await WalkAsync(mapId, start, Direction.South);
        await server.WaitPost(() => Assert.That(server.System<PullingSystem>().TryStartPull(mob, crate)));

        var arrived = await WalkUntilWrappedAsync(mob, p => p.Y > Edge - 3f, p => p.Y < -Edge - 1f);
        Assert.That(arrived, Is.Not.Null);
        await RunSecondsAsync(0.3f);

        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<PullingSystem>().IsPulling(mob), "the pull held");
            Assert.That(Vector2.Distance(PositionOf(mob), PositionOf(crate)), Is.LessThan(3f), "the crate came along");
        });
    }

    [Test]
    public async Task SomethingPastAnEdgeIsPutBack()
    {
        var server = Pair.Server;
        var (_, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 2f));
        EntityUid stray = default;

        await server.WaitPost(() => stray = server.EntMan.SpawnEntity(null, new MapCoordinates(new Vector2(0.5f, -Edge - 5f), mapId)));
        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
            Assert.That(PositionOf(stray).Y, Is.EqualTo(Edge - 5f).Within(0.01f), "put back at the opposite edge"));
    }

    [Test]
    public async Task RockAtOneEdgeBlocksAcrossTheOther()
    {
        var server = Pair.Server;
        var (planet, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        EntityUid rock = default;

        await server.WaitPost(() => rock = server.EntMan.SpawnEntity("KsTestWrapRock", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 0.5f))));
        await Pair.RunTicksSync(1);

        await server.WaitAssertion(() =>
        {
            var proxies = server.EntMan.EntityQuery<KsPlanetSeamProxyComponent>().ToList();
            Assert.That(proxies, Has.Count.EqualTo(1), "the rock got a stand-in");
            Assert.That(PositionOf(proxies[0].Owner), Is.EqualTo(new Vector2(0.5f, Edge + 0.5f)), "just past the north edge");
        });

        // Walking north into it stops at the seam instead of coming out inside the rock.
        var mob = await WalkAsync(mapId, new Vector2(0.5f, Edge - 3f), Direction.North);
        await RunSecondsAsync(2f);
        await server.WaitAssertion(() =>
            Assert.That(PositionOf(mob).Y, Is.InRange(Edge - 1f, Edge), "the mob is held at the seam by the rock across it"));

        await server.WaitPost(() => server.EntMan.DeleteEntity(rock));
        await Pair.RunTicksSync(1);
        await server.WaitAssertion(() =>
            Assert.That(server.EntMan.EntityQuery<KsPlanetSeamProxyComponent>().Any(), Is.False, "mined, the stand-in goes"));
    }

    [Test]
    public async Task SeamsComeAndGoWithTheirChunks()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        var (planet, mapId, viewer) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 2f));

        int Seams() => server.EntMan.EntityQuery<Content.Shared._KS14.Portal.KsPortalViewComponent>()
            .Count(v => server.EntMan.GetComponent<TransformComponent>(v.Owner).MapID == mapId);

        await server.WaitAssertion(() => Assert.That(Seams(), Is.GreaterThan(0), "seams along the streamed edge"));

        var elsewhere = await Pair.CreateTestMap();
        await server.WaitPost(() => server.System<SharedTransformSystem>().SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(2f);
        await server.WaitAssertion(() => Assert.That(Seams(), Is.Zero, "gone with the chunks"));
    }

    [Test]
    public async Task PlanetThatDoesNotWrapHasNoSeams()
    {
        var server = Pair.Server;
        var (_, mapId, _) = await PlanetWithViewerAsync("KsTestFlatPlanet", new Vector2(0.5f, -Edge + 2f));

        await server.WaitAssertion(() =>
        {
            var seams = server.EntMan.EntityQuery<Content.Shared._KS14.Portal.KsPortalViewComponent>()
                .Count(v => server.EntMan.GetComponent<TransformComponent>(v.Owner).MapID == mapId);
            Assert.That(seams, Is.Zero);
        });
    }

    [Test]
    public async Task PlayerNearAnEdgeGetsAnEyeAcrossIt()
    {
        var server = Pair.Server;
        var (_, _, viewer) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));

        await server.WaitAssertion(() =>
        {
            var eyes = Pair.Player!.ViewSubscriptions
                .Where(e => server.EntMan.HasComponent<KsPlanetMirrorEyeComponent>(e))
                .ToList();
            Assert.That(eyes, Has.Count.EqualTo(1), "one eye, across the south edge");
            Assert.That(PositionOf(eyes[0]), Is.EqualTo(new Vector2(0.5f, Edge + 6f)), "at the same spot across the planet");
        });

        await server.WaitPost(() => server.System<SharedTransformSystem>().SetWorldPosition(viewer, new Vector2(0.5f, 0.5f)));
        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
            Assert.That(Pair.Player!.ViewSubscriptions.Any(e => server.EntMan.HasComponent<KsPlanetMirrorEyeComponent>(e)), Is.False,
                "none in the middle of the planet"));
    }

    /// <summary>
    ///     With PVS on, what lies just across the seam reaches the client, while something as far off in another
    ///         direction doesn't.
    /// </summary>
    [Test]
    public async Task FarSideReachesTheClient()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, Robust.Shared.CVars.NetPVS, true);
        // Only the planet's own eyes, not the seam doorways' portal views, may send it.
        await OverrideCVar(Side.Server, KsCCVars.PortalPvsRange, 0f);
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));
        EntityUid across = default, away = default;

        await server.WaitPost(() =>
        {
            across = server.EntMan.SpawnEntity(null, new EntityCoordinates(planet, new Vector2(0.5f, Edge - 3f)));
            away = server.EntMan.SpawnEntity(null, new EntityCoordinates(planet, new Vector2(0.5f, 0.5f)));
        });
        await Pair.RunTicksSync(10);

        var acrossNet = server.EntMan.GetNetEntity(across);
        var awayNet = server.EntMan.GetNetEntity(away);

        await Pair.Client.WaitAssertion(() =>
        {
            Assert.That(Pair.Client.EntMan.TryGetEntity(acrossNet, out _), "what is across the seam was sent");
            Assert.That(Pair.Client.EntMan.TryGetEntity(awayNet, out _), Is.False, "what is far off was not");
        });
    }

    /// <summary>
    ///     Which parts of a view lie past the edges, and how far across the planet each is.
    /// </summary>
    [Test]
    public void ViewsAcrossTheEdges()
    {
        var size = new Vector2(128f, 128f);
        var views = new List<(Vector2 Shift, Box2 Region)>();

        KsPlanetWrap.ViewsAcross(size, Box2.CenteredAround(Vector2.Zero, new Vector2(30f, 20f)), views);
        Assert.That(views, Is.Empty, "nothing past the edges from the middle");

        // Looking over the north edge: one view, from the south of the planet.
        KsPlanetWrap.ViewsAcross(size, Box2.CenteredAround(new Vector2(0f, 60f), new Vector2(30f, 20f)), views);
        Assert.That(views, Has.Count.EqualTo(1));
        Assert.That(views[0].Shift, Is.EqualTo(new Vector2(0f, -128f)));
        Assert.That(views[0].Region, Is.EqualTo(new Box2(-15f, 64f, 15f, 70f)));

        // Looking over the north-east corner: east, north, and the corner itself, each drawn once.
        KsPlanetWrap.ViewsAcross(size, Box2.CenteredAround(new Vector2(60f, 60f), new Vector2(30f, 20f)), views);
        Assert.That(views.Select(v => v.Shift), Is.EquivalentTo(new[]
        {
            new Vector2(-128f, 0f),
            new Vector2(0f, -128f),
            new Vector2(-128f, -128f),
        }));

        var area = views.Sum(v => v.Region.Width * v.Region.Height);
        Assert.That(area, Is.EqualTo(30f * 20f - 19f * 14f).Within(0.01f), "together they cover exactly what lies off the planet");
    }
}
