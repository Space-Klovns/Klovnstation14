#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Planet;
using Content.Server._KS14.Planet.Seams;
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
public sealed partial class KsPlanetWrapTest : GameTest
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

- type: entity
  id: KsTestWrapExaminer
  components:
  - type: Eye
  - type: Examiner

- type: entity
  id: KsTestWrapWall
  components:
  - type: Occluder
    polygon:
    - -0.5,-0.5
    - 0.5,-0.5
    - -0.5,0.5
  - type: SunShadowCast
    points:
    - -0.5,-0.5
    - 0.5,-0.5
    - -0.5,0.5

- type: entity
  id: KsTestWrapGlow
  components:
  - type: Transform
    anchored: true
  - type: TileEmission
    color: ""#974988""

- type: entity
  id: KsTestWrapCrateSprite
  components:
  - type: Sprite
    sprite: Structures/Storage/Crates/generic.rsi
    state: icon

- type: entity
  id: KsTestWrapHostile
  components:
  - type: NpcFactionMember
    factions:
    - SimpleHostile

- type: entity
  id: KsTestWrapCrew
  components:
  - type: NpcFactionMember
    factions:
    - NanoTrasen

- type: entity
  id: KsTestWrapLamp
  components:
  - type: PointLight
    radius: 5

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
            planets.GetTerrain(planet);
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
    public async Task SeamsComeAndGoWithTheirChunksOnAPlanetThatWraps()
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.PlanetUnloadDelay, 0.5f);
        var (planet, mapId, viewer) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 2f));

        int Seams(MapId id) => server.EntMan.EntityQuery<Content.Shared._KS14.Portal.KsPortalViewComponent>()
            .Count(v => server.EntMan.GetComponent<TransformComponent>(v.Owner).MapID == id);

        await server.WaitAssertion(() => Assert.That(Seams(mapId), Is.GreaterThan(0), "seams along the streamed edge"));

        var elsewhere = await Pair.CreateTestMap();
        await server.WaitPost(() => server.System<SharedTransformSystem>().SetMapCoordinates(viewer, new MapCoordinates(Vector2.Zero, elsewhere.MapId)));
        await RunSecondsAsync(2f);
        await server.WaitAssertion(() => Assert.That(Seams(mapId), Is.Zero, "gone with the chunks"));

        // The control: a viewer at the same edge of a planet that doesn't wrap.
        var (flatPlanet, flatMapId, _) = await PlanetWithViewerAsync("KsTestFlatPlanet", new Vector2(0.5f, -Edge + 2f));
        await server.WaitAssertion(() =>
        {
            var flatGrid = server.EntMan.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(flatPlanet);
            Assert.That(server.System<SharedMapSystem>().GetAllTiles(flatPlanet, flatGrid).Any(), Is.True, "precondition: the flat planet streamed in around its viewer");
            Assert.That(Seams(flatMapId), Is.Zero, "a planet that doesn't wrap has no seams");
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
    /// <summary>
    ///     Reaching across an edge measures to what stands just across it, so something one tile across the seam is
    ///         within reach, and something solid across the seam still blocks the way to what lies behind it, however far
    ///         in it stands: a rock or a wall a few tiles across, deeper than the stand-ins past the edge go, blocks a
    ///         longer reach or look as it would on this side.
    /// </summary>
    [TestCase("KsTestWrapPlanet", true)]
    [TestCase("KsTestFlatPlanet", false)]
    public async Task ReachAcrossAnEdge(string proto, bool wraps)
    {
        var server = Pair.Server;
        var interaction = server.System<Content.Shared.Interaction.SharedInteractionSystem>();
        var examine = server.System<Content.Shared.Examine.ExamineSystemShared>();
        var (planet, mapId, _) = await PlanetWithViewerAsync(proto, new Vector2(0.5f, Edge - 4f));
        EntityUid user = default, near = default, rock = default, behind = default;

        await server.WaitPost(() =>
        {
            user = server.EntMan.SpawnEntity("KsTestWrapMover", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 0.4f)));
            near = server.EntMan.SpawnEntity("KsTestWrapMover", new EntityCoordinates(planet, new Vector2(-1f, -Edge + 0.4f)));
            rock = server.EntMan.SpawnEntity("KsTestWrapRock", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 0.5f)));
            behind = server.EntMan.SpawnEntity("KsTestWrapMover", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1.3f)));

            // Further in than any stand-in reaches: blocking from across the seam depends on the ray going on there.
            server.EntMan.SpawnEntity("KsTestWrapRock", new EntityCoordinates(planet, new Vector2(8.5f, -Edge + 4.5f)));
            server.EntMan.SpawnEntity("KsTestWrapWall", new EntityCoordinates(planet, new Vector2(12.5f, -Edge + 4.5f)));
        });
        await Pair.RunTicksSync(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(interaction.InRangeUnobstructed(user, near), Is.EqualTo(wraps), "someone just across the edge");
            Assert.That(interaction.InRangeUnobstructed(user, rock), Is.EqualTo(wraps), "the rock across the edge, past its own stand-in");
            Assert.That(server.System<Content.Shared.Examine.ExamineSystemShared>().InRangeUnOccluded(user, near), Is.EqualTo(wraps), "examined across the edge");
            Assert.That(interaction.InRangeUnobstructed(user, behind), Is.False, "behind the rock across the edge");
            Assert.That(interaction.InRangeUnobstructed(
                new MapCoordinates(new Vector2(4.5f, Edge - 0.4f), mapId),
                new MapCoordinates(new Vector2(4.5f, -Edge + 0.4f), mapId)), Is.EqualTo(wraps), "a point just across the edge");

            // Six tiles across the seam, within range only where it wraps; past the rock and the wall, out of reach
            //      and out of sight, beside them, in both.
            MapCoordinates At(float x, float y) => new(new Vector2(x, y), mapId);
            Assert.That(interaction.InRangeUnobstructed(At(16.5f, Edge - 0.4f), At(16.5f, -Edge + 6f), 10f), Is.EqualTo(wraps),
                "a point a few tiles across the edge, with nothing between");
            Assert.That(interaction.InRangeUnobstructed(At(8.5f, Edge - 0.4f), At(8.5f, -Edge + 6f), 10f), Is.False,
                "a point behind a rock a few tiles across the edge");
            Assert.That(examine.InRangeUnOccluded(At(16.5f, Edge - 0.4f), At(16.5f, -Edge + 6f), 10f, null), Is.EqualTo(wraps),
                "seen a few tiles across the edge, with nothing between");
            Assert.That(examine.InRangeUnOccluded(At(12.5f, Edge - 0.4f), At(12.5f, -Edge + 6f), 10f, null), Is.False,
                "not seen behind a wall a few tiles across the edge");
        });
    }
    /// <summary>
    ///     A ray that reaches an edge goes on from the opposite one, hitting what really stands there rather than the
    ///         stand-ins past the edge.
    /// </summary>
    [TestCase("KsTestWrapPlanet", true)]
    [TestCase("KsTestFlatPlanet", false)]
    public async Task RayGoesOnAcrossAnEdge(string proto, bool wraps)
    {
        var server = Pair.Server;
        var physics = server.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>();
        var rays = server.System<KsPlanetWrapSystem>();
        var (planet, mapId, _) = await PlanetWithViewerAsync(proto, new Vector2(0.5f, Edge - 4f));
        EntityUid mob = default, rock = default;

        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestWrapMover", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1.5f)));
            rock = server.EntMan.SpawnEntity("KsTestWrapRock", new EntityCoordinates(planet, new Vector2(4.5f, -Edge + 0.5f)));
        });
        await Pair.RunTicksSync(1);

        List<Robust.Shared.Physics.RayCastResults> Cast(float x)
        {
            var origin = new Vector2(x, Edge - 2f);
            var mask = (int) (Content.Shared.Physics.CollisionGroup.Impassable | Content.Shared.Physics.CollisionGroup.MidImpassable);
            var ray = new Robust.Shared.Physics.CollisionRay(origin, Vector2.UnitY, mask);
            var results = physics.IntersectRay(mapId, ray, 10f, null, false).ToList();
            rays.ContinueAcross(mapId, origin, Vector2.UnitY, 10f, mask, null, results);
            return results;
        }

        await server.WaitAssertion(() =>
        {
            var atMob = Cast(0.5f);
            var atRock = Cast(4.5f);

            if (!wraps)
            {
                Assert.That(atMob, Is.Empty, "nothing past the edge of a planet that does not wrap");
                Assert.That(atRock, Is.Empty);
                return;
            }

            Assert.That(atMob.Select(h => h.HitEntity), Is.EqualTo(new[] { mob }), "the mob just across the edge");
            Assert.That(atMob[0].Distance, Is.EqualTo(3.25f).Within(0.05f), "as far as it is, through the edge");
            Assert.That(atMob[0].HitPos.Y, Is.LessThan(0f), "where it really stands");
            Assert.That(atRock.Select(h => h.HitEntity), Is.EqualTo(new[] { rock }), "the rock itself, not its stand-in");
        });
    }
    /// <summary>
    ///     A light near an edge gets a copy on the client past the opposite edge, where its light falls across the seam;
    ///         a light away from the edges, or across the planet from the viewer, gets none.
    /// </summary>
    [Test]
    public async Task LightNearAnEdgeShinesAcrossIt()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));
        EntityUid near = default;

        await server.WaitPost(() =>
        {
            near = server.EntMan.SpawnEntity("KsTestWrapLamp", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 2f)));
            server.EntMan.SpawnEntity("KsTestWrapLamp", new EntityCoordinates(planet, new Vector2(40.5f, 0.5f)));
            server.EntMan.SpawnEntity("KsTestWrapLamp", new EntityCoordinates(planet, new Vector2(60.5f, Edge - 2f)));
        });
        await RunSecondsAsync(0.5f);

        List<Vector2> Copies()
        {
            var transform = client.System<SharedTransformSystem>();
            var copies = new List<Vector2>();
            var query = client.EntMan.AllEntityQueryEnumerator<KsPlanetWrapCopyComponent, TransformComponent>();

            while (query.MoveNext(out var uid, out _, out _))
            {
                copies.Add(transform.GetWorldPosition(uid));
            }

            return copies;
        }

        await client.WaitAssertion(() =>
            Assert.That(Copies(), Is.EqualTo(new[] { new Vector2(0.5f, -Edge - 2f) }), "one copy, of the lamp at the north edge, past the south one"));

        await server.WaitPost(() => server.System<Robust.Server.GameObjects.PointLightSystem>().SetEnabled(near, false));
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() => Assert.That(Copies(), Is.Empty, "switched off, it is gone"));
    }

    /// <summary>
    ///     A click past a wrapping planet's edge is taken where what it shows stands, across the planet.
    /// </summary>
    [Test]
    public async Task ClickPastAnEdgeIsTakenAcrossThePlanet()
    {
        var client = Pair.Client;
        var (_, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));
        var (_, flatMapId, _) = await PlanetWithViewerAsync("KsTestFlatPlanet", new Vector2(0.5f, -Edge + 6f));

        await client.WaitAssertion(() =>
        {
            Assert.That(Content.Client._KS14.Planet.KsPlanetWrapClick.TryWrap(client.EntMan, new MapCoordinates(new Vector2(0.5f, -Edge - 2f), mapId), out var wrapped), Is.True);
            Assert.That(wrapped.Position, Is.EqualTo(new Vector2(0.5f, Edge - 2f)), "past the south edge, at the north one");

            Assert.That(Content.Client._KS14.Planet.KsPlanetWrapClick.TryWrap(client.EntMan, new MapCoordinates(new Vector2(Edge + 1f, Edge + 1f), mapId), out wrapped), Is.True);
            Assert.That(wrapped.Position, Is.EqualTo(new Vector2(-Edge + 1f, -Edge + 1f)), "past a corner, at the opposite one");

            Assert.That(Content.Client._KS14.Planet.KsPlanetWrapClick.TryWrap(client.EntMan, new MapCoordinates(new Vector2(0.5f, -Edge + 2f), mapId), out _), Is.False, "on the planet");
            Assert.That(Content.Client._KS14.Planet.KsPlanetWrapClick.TryWrap(client.EntMan, new MapCoordinates(new Vector2(0.5f, -Edge - 2f), flatMapId), out _), Is.False, "a planet that does not wrap");
        });
    }
    /// <summary>
    ///     Something just across the edge can be examined from this side; on a planet that does not wrap, the same
    ///         thing is a planet's width away.
    /// </summary>
    [TestCase("KsTestWrapPlanet", true)]
    [TestCase("KsTestFlatPlanet", false)]
    public async Task ExamineAcrossAnEdge(string proto, bool wraps)
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync(proto, new Vector2(0.5f, Edge - 4f));
        EntityUid examiner = default, target = default;

        await server.WaitPost(() =>
        {
            examiner = server.EntMan.SpawnEntity("KsTestWrapExaminer", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 1f)));
            target = server.EntMan.SpawnEntity("KsTestWrapLamp", new EntityCoordinates(planet, new Vector2(1.5f, -Edge + 1f)));
            server.PlayerMan.SetAttachedEntity(Pair.Player!, examiner);
        });
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() =>
        {
            var examine = client.System<Content.Shared.Examine.ExamineSystemShared>();
            var transform = client.System<SharedTransformSystem>();
            var examinerAt = transform.GetMapCoordinates(Pair.ToClientUid(examiner));
            var targetAt = transform.GetMapCoordinates(Pair.ToClientUid(target));

            // The headless client has no view of its own, so the check the window makes is given one.
            var view = new Box2Rotated(Box2.CenteredAround(examinerAt.Position, new Vector2(15f, 15f)));
            Assert.That(client.System<Content.Client.Examine.ExamineSystem>().KsIsInView(view, examinerAt, targetAt), Is.EqualTo(wraps), "in view");
            Assert.That(examine.InRangeUnOccluded(Pair.ToClientUid(examiner), Pair.ToClientUid(target)), Is.EqualTo(wraps), "in range");
        });
    }
    /// <summary>
    ///     Walking across the seam keeps the side walked from in view throughout, so its decals, shown past the new
    ///         edge, never drop out to be sent again; taken far away, they do drop out.
    /// </summary>
    [Test]
    public async Task CrossingKeepsTheSideLeftInView()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        await OverrideCVar(Side.Server, Robust.Shared.CVars.NetPVS, true);
        await OverrideCVar(Side.Server, KsCCVars.PortalPvsRange, 0f);
        var (planet, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));

        var decalAt = new Vector2(0.5f, Edge - 3f);
        var chunk = new Vector2i(0, (int) MathF.Floor(decalAt.Y / 16f));
        EntityUid mob = default;

        await server.WaitPost(() =>
        {
            mob = server.EntMan.SpawnEntity("KsTestWrapMover", new MapCoordinates(new Vector2(0.5f, Edge - 2f), mapId));
            server.PlayerMan.SetAttachedEntity(Pair.Player!, mob);
            var decal = server.ProtoMan.EnumeratePrototypes<Content.Shared.Decals.DecalPrototype>().First().ID;
            Assert.That(server.System<Content.Server.Decals.DecalSystem>().TryAddDecal(decal, new EntityCoordinates(planet, decalAt), out _));
        });
        await Pair.RunTicksSync(5);

        bool DecalsShown()
        {
            var shown = false;
            client.WaitPost(() => shown = client.System<Robust.Client.GameStates.ClientChunkEntitySystem>()
                .TryGetChunk(Pair.ToClientUid(planet), chunk, out _)).Wait();
            return shown;
        }

        Assert.That(DecalsShown(), "the decal's chunk reached the client");

        await server.WaitPost(() =>
        {
            var mover = new Entity<InputMoverComponent>(mob, server.EntMan.GetComponent<InputMoverComponent>(mob));
            server.EntMan.System<SharedMoverController>().SetVelocityDirection(mover, Direction.North, subTick: 0, enabled: true);
        });

        var crossed = false;
        var tickRate = server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;

        for (var tick = 0; tick < 3 * tickRate; tick++)
        {
            await Pair.RunTicksSync(1);
            Assert.That(DecalsShown(), $"the side walked from stayed in view, tick {tick}");

            await server.WaitPost(() => crossed |= PositionOf(mob).Y < 0f);

            if (crossed && tick > 2 * tickRate)
                break;
        }

        Assert.That(crossed, "the mob crossed the seam");

        await server.WaitPost(() => server.System<SharedTransformSystem>().SetWorldPosition(mob, new Vector2(40.5f, 0.5f)));
        await RunSecondsAsync(1f);
        Assert.That(DecalsShown(), Is.False, "taken far away, the decals drop out");
    }
    /// <summary>
    ///     A wall across the edge, in view past it, gets an occluder copy where it shows, of its own shape, so it casts
    ///         shadows and blocks sight there; a wall away from the edges gets none, and the copy goes with its wall.
    ///         A wall on this side, between the viewer and the edge, is copied past the opposite edge, where the view
    ///         past this one is rendered from, so it shades that view too; one behind the viewer is not. Copies cast sun
    ///         shadows of their wall's shape.
    /// </summary>
    [Test]
    public async Task WallAcrossAnEdgeCastsShadowsPastIt()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));
        EntityUid wall = default, near = default;

        await server.WaitPost(() =>
        {
            wall = server.EntMan.SpawnEntity("KsTestWrapWall", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 2f)));
            server.EntMan.SpawnEntity("KsTestWrapWall", new EntityCoordinates(planet, new Vector2(0.5f, 0.5f)));
            near = server.EntMan.SpawnEntity("KsTestWrapWall", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 3f)));
            server.EntMan.SpawnEntity("KsTestWrapWall", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 12f)));
        });
        await RunSecondsAsync(0.5f);

        List<(Vector2 Position, int Corners)> Occluders()
        {
            var transform = client.System<SharedTransformSystem>();
            var copies = new List<(Vector2, int)>();
            var query = client.EntMan.AllEntityQueryEnumerator<KsPlanetWrapCopyComponent, OccluderComponent>();

            while (query.MoveNext(out var uid, out _, out var occluder))
            {
                var sunShadow = client.EntMan.GetComponentOrNull<Content.Shared.Light.Components.SunShadowCastComponent>(uid);
                copies.Add((transform.GetWorldPosition(uid), occluder.Enabled && sunShadow?.Points.Length == 3 ? occluder.Polygon.Length : 0));
            }

            return copies;
        }

        await client.WaitAssertion(() =>
            Assert.That(Occluders(), Is.EquivalentTo(new[] { (new Vector2(0.5f, -Edge - 2f), 3), (new Vector2(0.5f, Edge + 3f), 3) }),
                "the wall at the north edge copied past the south one, and the one between the viewer and the south edge past the north one, each of its shape, on and casting sun shadows"));

        await server.WaitPost(() =>
        {
            server.EntMan.DeleteEntity(wall);
            server.EntMan.DeleteEntity(near);
        });
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() => Assert.That(Occluders(), Is.Empty, "mined, their copies go"));
    }

    /// <summary>
    ///     A glowing tile just across an edge glows past it, drawn shifted to where it shows there, so liquid plasma's glow
    ///         runs on over the seam; a view away from it gets none of it.
    /// </summary>
    [Test]
    public async Task GlowingTileAcrossAnEdgeGlowsPastIt()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 6f));
        EntityUid glow = default;

        await server.WaitPost(() =>
            glow = server.EntMan.SpawnEntity("KsTestWrapGlow", new EntityCoordinates(planet, new Vector2(3.5f, -Edge + 0.5f))));
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() =>
        {
            var overlay = client.ResolveDependency<Robust.Client.Graphics.IOverlayManager>().GetOverlay<Content.Client.Light.TileEmissionOverlay>();
            var mapId = client.EntMan.GetComponent<TransformComponent>(Pair.ToClientUid(planet)).MapID;
            var clientGlow = Pair.ToClientUid(glow);
            var emitters = new List<(Entity<Content.Shared.Light.Components.TileEmissionComponent> Emitter, Entity<Robust.Shared.Map.Components.MapGridComponent> Grid, Vector2 Shift)>();

            List<(EntityUid, Vector2)> Found(Box2 bounds)
            {
                overlay.KsGatherEmitters(mapId, new Box2Rotated(bounds), emitters);
                return emitters.Select(e => (e.Emitter.Owner, e.Shift)).ToList();
            }

            Assert.That(Found(new Box2(0f, Edge, 8f, Edge + 4f)), Is.EqualTo(new[] { (clientGlow, new Vector2(0f, -2f * Edge)) }),
                "past the north edge, the tile on the south one, shifted to show there");
            Assert.That(Found(new Box2(0f, -Edge, 8f, -Edge + 4f)), Is.EqualTo(new[] { (clientGlow, Vector2.Zero) }),
                "beside it, where it stands");
            Assert.That(Found(new Box2(0f, 0f, 8f, 8f)), Is.Empty, "away from it, none");
        });
    }

    /// <summary>
    ///     A sprite across the edge that hangs over it is drawn where it hangs over this side; one further in is not, nor
    ///         a rock on the edge, whose lips only look as if they hang over it and which the view past the edge draws.
    /// </summary>
    [Test]
    public async Task SpriteHangingOverTheFarEdgeIsDrawnThisSide()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, -Edge + 6f));
        EntityUid hanging = default;

        await server.WaitPost(() =>
        {
            hanging = server.EntMan.SpawnEntity("KsTestWrapCrateSprite", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 0.3f)));
            server.EntMan.SpawnEntity("KsTestWrapCrateSprite", new EntityCoordinates(planet, new Vector2(3.5f, Edge - 3f)));
            server.EntMan.SpawnEntity("WallRockSnow", new EntityCoordinates(planet, new Vector2(6.5f, Edge - 0.5f)));
        });
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() =>
        {
            var copies = client.System<Content.Client._KS14.Planet.KsPlanetWrapCopySystem>();
            copies.GatherOverhanging(client.ResolveDependency<Robust.Client.Graphics.IEyeManager>().CurrentEye);
            var overhanging = copies.Overhanging;
            Assert.That(overhanging, Is.EqualTo(new[] { (Pair.ToClientUid(hanging), new Vector2(0f, -2f * Edge)) }));
        });
    }
    /// <summary>
    ///     A path between two spots a few tiles apart across the seam goes across it, a few polys long; on a planet that
    ///         does not wrap, there is no such short way.
    /// </summary>
    [TestCase("KsTestWrapPlanet", true)]
    [TestCase("KsTestFlatPlanet", false)]
    public async Task PathGoesAcrossTheSeam(string proto, bool wraps)
    {
        var server = Pair.Server;
        var pathfinding = server.System<Content.Server.NPC.Pathfinding.PathfindingSystem>();
        var (planet, _, _) = await PlanetWithViewerAsync(proto, new Vector2(0.5f, Edge - 4f));
        await RunSecondsAsync(2f);

        Task<Content.Server.NPC.Pathfinding.PathResultEvent> pathTask = default!;
        await server.WaitPost(() => pathTask = pathfinding.GetPath(
            new EntityCoordinates(planet, new Vector2(0.5f, Edge - 1.5f)),
            new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1.5f)),
            0f,
            Content.Server.NPC.Pathfinding.PathfindingSystem.PathfindingCollisionLayer,
            Content.Server.NPC.Pathfinding.PathfindingSystem.PathfindingCollisionMask,
            System.Threading.CancellationToken.None,
            Content.Server.NPC.Pathfinding.PathFlags.None));

        for (var i = 0; i < 300 && !pathTask.IsCompleted; i++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(pathTask.IsCompletedSuccessfully, "the path request never finished");
        var result = await pathTask;

        if (wraps)
        {
            Assert.That(result.Result, Is.EqualTo(Content.Server.NPC.Pathfinding.PathResult.Path));
            Assert.That(result.Path, Has.Count.LessThan(12), "three tiles, across the seam");
        }
        else
        {
            Assert.That(result.Result != Content.Server.NPC.Pathfinding.PathResult.Path || result.Path.Count > 60, "no short way");
        }
    }
    /// <summary>
    ///     An NPC sent to a spot a few tiles away across the seam walks there through it, rather than the long way round
    ///         the planet.
    /// </summary>
    /// <param name="across">Where along the seam: near the end of one of its doorways, or in the middle of one.</param>
    [Test]
    public async Task NpcWalksAcrossTheSeam([Values(0.5f, 8.5f)] float across)
    {
        var server = Pair.Server;
        var (planet, mapId, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(across, Edge - 4f));
        await RunSecondsAsync(1f);
        EntityUid npc = default;
        var destination = new Vector2(across, -Edge + 2.5f);

        await server.WaitPost(() =>
        {
            npc = server.EntMan.SpawnEntity("KsTestWrapMover", new MapCoordinates(new Vector2(across, Edge - 2.5f), mapId));
            server.EntMan.EnsureComponent<Content.Shared.NPC.ActiveNPCComponent>(npc);
            server.System<Content.Server.NPC.Systems.NPCSteeringSystem>().Register(npc, new EntityCoordinates(planet, destination));
        });

        var crossed = false;
        var arrived = false;
        var lowest = float.MaxValue;
        var strayed = 0f;

        for (var step = 0; step < 10 * 30 && !arrived; step++)
        {
            await Pair.RunTicksSync(2);

            await server.WaitPost(() =>
            {
                var position = PositionOf(npc);
                crossed |= position.Y < 0f;
                strayed = MathF.Max(strayed, MathF.Abs(position.X - across));
                lowest = MathF.Min(lowest, crossed ? float.MaxValue : position.Y);
                arrived = crossed && (position - destination).Length() < 1.5f;
            });
        }

        Assert.That(lowest, Is.GreaterThan(Edge - 4f), "it never set off the long way, south");
        Assert.That(crossed, "it went through the seam");
        Assert.That(arrived, "and got there");
        Assert.That(strayed, Is.LessThan(2f), "it went straight through, not along the seam");
    }
    /// <summary>
    ///     An NPC notices a hostile standing just across the seam, and reckons it as near as it is; on a planet that
    ///         does not wrap, it is a planet's width away.
    /// </summary>
    [TestCase("KsTestWrapPlanet", true)]
    [TestCase("KsTestFlatPlanet", false)]
    public async Task NpcNoticesAHostileAcrossTheSeam(string proto, bool wraps)
    {
        var server = Pair.Server;
        var (planet, _, _) = await PlanetWithViewerAsync(proto, new Vector2(0.5f, Edge - 4f));
        EntityUid npc = default, crew = default;

        await server.WaitPost(() =>
        {
            npc = server.EntMan.SpawnEntity("KsTestWrapHostile", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 1f)));
            crew = server.EntMan.SpawnEntity("KsTestWrapCrew", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1f)));
        });
        await Pair.RunTicksSync(1);

        await server.WaitAssertion(() =>
        {
            var hostiles = server.System<Content.Shared.NPC.Systems.NpcFactionSystem>().GetNearbyHostiles(npc, 5f).ToList();
            Assert.That(hostiles, wraps ? Is.EqualTo(new[] { crew }) : Is.Empty, "noticed across the seam");

            var near = server.System<KsPlanetWrapSystem>().InRange(
                server.EntMan.GetComponent<TransformComponent>(npc).Coordinates,
                server.EntMan.GetComponent<TransformComponent>(crew).Coordinates,
                2.5f);
            Assert.That(near, Is.EqualTo(wraps), "two tiles off, through the seam");
        });
    }
    /// <summary>
    ///     A rock on an edge joins a rock across the seam, drawing no lip into it; one with nothing across draws its lip.
    /// </summary>
    [Test]
    public async Task RocksJoinAcrossTheSeam()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        EntityUid joined = default, alone = default;

        await server.WaitPost(() =>
        {
            joined = server.EntMan.SpawnEntity("WallRockSnow", new EntityCoordinates(planet, new Vector2(0.5f, Edge - 0.5f)));
            server.EntMan.SpawnEntity("WallRockSnow", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 0.5f)));
            alone = server.EntMan.SpawnEntity("WallRockSnow", new EntityCoordinates(planet, new Vector2(4.5f, Edge - 0.5f)));
        });
        await RunSecondsAsync(0.5f);

        await client.WaitAssertion(() =>
        {
            // Layers as WallRockSnow lists them: the rock, then its south, east, north and west lips.
            const int northLip = 3;
            Assert.That(client.EntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(Pair.ToClientUid(joined))[northLip].Visible, Is.False,
                "no lip into the rock across the seam");
            Assert.That(client.EntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(Pair.ToClientUid(alone))[northLip].Visible, Is.True,
                "a lip where nothing is across");
        });
    }
    /// <summary>
    ///     A planet's own hostile mobs, one fighting up close and one from range, notice someone a few tiles across the
    ///         seam and hurt them, as they would someone the same distance away on their own side.
    /// </summary>
    [TestCase("MobGoliath")]
    [TestCase("MobWatcherIcewing")]
    public async Task PlanetMobAttacksAcrossTheSeam(string mob)
    {
        var server = Pair.Server;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        await RunSecondsAsync(1f);
        EntityUid victim = default;

        await server.WaitPost(() =>
        {
            server.EntMan.SpawnEntity(mob, new EntityCoordinates(planet, new Vector2(0.5f, Edge - 1.5f)));
            victim = server.EntMan.SpawnEntity("MobHuman", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1.5f)));
        });

        var hurt = false;
        var tickRate = server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate;

        for (var second = 0; second < 30 && !hurt; second++)
        {
            await Pair.RunTicksSync(tickRate);
            await server.WaitPost(() =>
                hurt = server.System<Content.Shared.Damage.Systems.DamageableSystem>().GetTotalDamage(victim) > 0);
        }

        Assert.That(hurt, $"the {mob} hurt the human across the seam");
    }

    /// <summary>
    ///     An NPC with perception, such as an operative, sees a hostile just across the seam; a rock just across it, in
    ///         between, hides the hostile as it would anywhere else.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OperativeSeesAcrossTheSeam(bool rockBetween)
    {
        var server = Pair.Server;
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, false);
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        var perception = server.System<Content.Server._KS14.NPC.Perception.NpcPerceptionSystem>();
        EntityUid observer = default, target = default;

        await server.WaitPost(() =>
        {
            observer = server.EntMan.SpawnEntity(Tests._KS14.NPC.KsNpcSquadTestHelpers.LonerMob,
                new EntityCoordinates(planet, new Vector2(0.5f, Edge - 2.5f)));
            server.System<Content.Server.NPC.Systems.NPCSystem>().SleepNPC(observer);
            target = server.EntMan.SpawnEntity(Tests._KS14.NPC.KsNpcSquadTestHelpers.NanoTrasenMob,
                new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 2.5f)));
            server.System<Content.Server.NPC.Systems.NPCSystem>().SleepNPC(target);

            if (rockBetween)
                server.EntMan.SpawnEntity("WallRockSnow", new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 0.5f)));
        });

        await RunSecondsAsync(0.5f);

        await server.WaitAssertion(() =>
        {
            perception.UpdateNow(observer);
            Assert.That(perception.IsVisible(observer, target), Is.EqualTo(!rockBetween),
                rockBetween ? "the rock across the seam hides the hostile" : "the hostile 5 tiles across the seam is seen");
        });
    }

    /// <summary>
    ///     Gunfire just across the seam is heard by an NPC on this side of it.
    /// </summary>
    [Test]
    public async Task NpcHearsADisturbanceAcrossTheSeam()
    {
        var server = Pair.Server;
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        EntityUid listener = default;

        await server.WaitPost(() =>
        {
            listener = server.EntMan.SpawnEntity(Tests._KS14.NPC.KsNpcSquadTestHelpers.SyndicateMob,
                new EntityCoordinates(planet, new Vector2(0.5f, Edge - 2.5f)));
            server.System<Content.Server.NPC.Systems.NPCSystem>().SleepNPC(listener);
        });

        await server.WaitAssertion(() =>
        {
            server.System<Content.Server._KS14.NPC.Systems.NpcSensorSystem>()
                .DoDisturbance(new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 1.5f)), 6f);

            var sensors = server.EntMan.GetComponent<Content.Server._KS14.NPC.Components.NpcSensorsComponent>(listener);
            Assert.That(sensors.AggregatedEffects.ContainsKey(Content.Server._KS14.NPC.Systems.NpcSensorSystem.DisturbanceCoordinatesSensorKey),
                "gunfire 4 tiles across the seam is heard");
        });
    }

    /// <summary>
    ///     A sound just across the seam is heard from across it, beside the listener, not from the far side of the planet,
    ///         which is out of hearing.
    /// </summary>
    [Test]
    public async Task SoundAcrossTheSeamIsHeardFromAcrossIt()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var listenerAt = new Vector2(0.5f, Edge - 4f);
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", listenerAt);

        await server.WaitPost(() =>
            server.System<Robust.Shared.Audio.Systems.SharedAudioSystem>().PlayPvs(
                new Robust.Shared.Audio.SoundPathSpecifier("/Audio/Effects/thudswoosh.ogg"),
                new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 2f)),
                Robust.Shared.Audio.AudioParams.Default.WithLoop(true)));

        await RunSecondsAsync(1f);

        await client.WaitAssertion(() =>
        {
            var heard = new List<Vector2>();
            var query = client.EntMan.AllEntityQueryEnumerator<Robust.Shared.Audio.Components.AudioComponent>();

            while (query.MoveNext(out var audio))
            {
                heard.Add(audio.Position);
            }

            Assert.That(heard, Has.Count.EqualTo(1), "the sound reached the client");
            Assert.That(Vector2.Distance(heard[0], new Vector2(0.5f, Edge + 2f)), Is.LessThan(0.5f),
                $"the sound is placed across the seam from the listener, at {heard[0]}");
        });
    }
}
