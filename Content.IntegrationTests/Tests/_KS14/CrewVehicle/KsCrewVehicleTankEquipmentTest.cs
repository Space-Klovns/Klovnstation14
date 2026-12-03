#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle.AmmoPort;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Physics;
using Content.Shared.Storage;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     The tank's equipment (its driver's console and its breech) stops people and can be climbed onto, like a table,
///         and leaves every seat, the hatch, the racks and the loaders reachable on foot.
/// </summary>
[TestOf(typeof(ClimbSystem))]
public sealed class KsCrewVehicleTankEquipmentTest : KsCrewVehicleDriveTestBase
{
    private static readonly EntProtoId Tank = "KsCrewVehicleTank";
    private static readonly EntProtoId DriverConsole = "KsCrewVehicleInteriorDriverConsoleTank";
    private static readonly EntProtoId Breech = "KsCrewVehicleAmmoPortTankCannon";

    /// <summary>
    ///     The resolution of the walk map, in metres.
    /// </summary>
    private const float CellSize = 0.05f;

    /// <summary>
    ///     Whether <paramref name="uid"/> is in the cabin. Not by its parent: what stands off the grid's tiles (the walls
    ///         round the floor) is on the interior's map, not the grid, and the grid is at the map's origin, unturned, so
    ///         world positions are the grid's.
    /// </summary>
    private bool InCabin(HullScene scene, EntityUid uid)
    {
        return SComp<TransformComponent>(uid).MapUid == SComp<TransformComponent>(scene.InteriorGrid).MapUid;
    }

    private EntityUid FindInCabin(HullScene scene, EntProtoId prototype)
    {
        return SEntMan.AllEntities<MetaDataComponent>()
            .Single(candidate => candidate.Comp.EntityPrototype?.ID == prototype.Id && InCabin(scene, candidate)).Owner;
    }

    /// <summary>
    ///     The boxes of <paramref name="uid"/>'s hard fixtures that something on <paramref name="layers"/> bumps into, by
    ///         fixture name, in the world.
    /// </summary>
    private Dictionary<string, Box2> HardBoxes(EntityUid uid, CollisionGroup layers = CollisionGroup.MobMask)
    {
        var (position, rotation) = Transform.GetWorldPositionRotation(uid);
        var transform = new Robust.Shared.Physics.Transform(position, (float)rotation.Theta);
        var boxes = new Dictionary<string, Box2>();
        if (!SEntMan.TryGetComponent<FixturesComponent>(uid, out var fixturesComponent))
            return boxes;

        foreach (var (name, fixture) in fixturesComponent.Fixtures)
        {
            if (fixture.Hard && (fixture.CollisionLayer & (int)layers) != 0)
                boxes[name] = fixture.Shape.ComputeAABB(transform, 0);
        }

        return boxes;
    }

    private float MobRadius()
    {
        var radius = 0f;
        foreach (var fixture in SComp<FixturesComponent>(SPlayer).Fixtures.Values)
        {
            if (fixture.Hard && fixture.Shape is PhysShapeCircle circle)
                radius = Math.Max(radius, circle.Radius);
        }

        Assert.That(radius, Is.GreaterThan(0f), "precondition: the mob is a circle");
        return radius;
    }

    private async Task PlaceAsync(HullScene scene, Vector2 position)
    {
        await Server.WaitPost(() =>
            Transform.SetCoordinates(SPlayer, new Robust.Shared.Map.EntityCoordinates(scene.InteriorGrid, position)));
        await RunTicks(10);
        await Server.WaitAssertion(() =>
            Assert.That((Transform.GetWorldPosition(SPlayer) - position).Length(), Is.LessThan(0.02f),
                "precondition: standing where it was put, nothing pushing it"));
    }

    /// <summary>
    ///     A start a <paramref name="distance"/> short of <paramref name="box"/>'s face that something walking in
    ///         <paramref name="direction"/> meets, in line with a point <paramref name="fraction"/> of the way along it.
    /// </summary>
    private static Vector2 StartFacing(Box2 box, DirectionFlag direction, float distance, float fraction = 0.5f)
    {
        return direction switch
        {
            DirectionFlag.East => new Vector2(box.Left - distance, box.Bottom + fraction * box.Height),
            DirectionFlag.West => new Vector2(box.Right + distance, box.Bottom + fraction * box.Height),
            DirectionFlag.North => new Vector2(box.Left + fraction * box.Width, box.Bottom - distance),
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };
    }

    /// <summary>
    ///     Where something of <paramref name="radius"/> walking in <paramref name="direction"/> stops against
    ///         <paramref name="box"/>, and where <paramref name="position"/> got to, along the way it walks.
    /// </summary>
    private static (float Expected, float Reached) StopAgainst(Box2 box, DirectionFlag direction, float radius, Vector2 position)
    {
        return direction switch
        {
            DirectionFlag.East => (box.Left - radius, position.X),
            DirectionFlag.West => (box.Right + radius, position.X),
            DirectionFlag.North => (box.Bottom - radius, position.Y),
            _ => throw new ArgumentOutOfRangeException(nameof(direction)),
        };
    }

    /// <summary>
    ///     Walking into each box of each piece of equipment stops the mob at its edge, as far from it as the mob's own
    ///         radius: the console's two boxes and the platform's edge above them from the west, the breech's guard from
    ///         the south.
    /// </summary>
    [TestCase("KsCrewVehicleInteriorDriverConsoleTank", "fix1", DirectionFlag.East, 0.5f)]
    [TestCase("KsCrewVehicleInteriorDriverConsoleTank", "fix2", DirectionFlag.East, 0.5f)]
    [TestCase("KsCrewVehicleInteriorDriverConsoleTank", "fix4", DirectionFlag.East, 0.5f)]
    [TestCase("KsCrewVehicleAmmoPortTankCannon", "fix1", DirectionFlag.North, 0.9f)]
    public async Task WalkingIntoEquipmentStopsAtItsEdge(string prototypeId, string fixtureName, DirectionFlag direction, float fraction)
    {
        var scene = await SpawnHullAsync(new Vector2(0f, 5f), Tank);

        var box = default(Box2);
        var radius = 0f;
        await Server.WaitAssertion(() =>
        {
            // Whatever it collides with: whether a mob does is what the walk below finds out.
            var boxes = HardBoxes(FindInCabin(scene, prototypeId), CollisionGroup.AllMask);
            Assert.That(boxes, Contains.Key(fixtureName), "precondition: the piece has this hard box");
            box = boxes[fixtureName];
            radius = MobRadius();
        });

        // A little way off its face, in line with its middle.
        await PlaceAsync(scene, StartFacing(box, direction, 1f, fraction));

        await SetMovementKey(direction, Robust.Shared.Input.BoundKeyState.Down);
        await RunTicks(TickRate * 2);
        await SetMovementKey(direction, Robust.Shared.Input.BoundKeyState.Up);

        await Server.WaitAssertion(() =>
        {
            var position = Transform.GetWorldPosition(SPlayer);
            var (expected, reached) = StopAgainst(box, direction, radius, position);
            Assert.That(reached, Is.EqualTo(expected).Within(0.06f),
                $"{prototypeId} {fixtureName} stops it at its edge, a radius short of it ({expected}), got {position}");
        });
    }

    /// <summary>
    ///     The radius of the probe that walks into the ledges, in metres: small enough to reach a ledge box a mob's
    ///         circle can't (the kick plate beside the wall, the breech's base).
    /// </summary>
    private const float ProbeRadius = 0.02f;

    /// <summary>
    ///     The ledges the equipment is attached to (the kick plate under the console, the breech's base) are solid like
    ///         the rest of it: a small body that hits one from the open side stops at its face. A mob can't be the
    ///         walker here, as these are in space a mob's circle doesn't fit in (a hand's breadth off the wall, under
    ///         the breech's guard); so the walker is a probe with a mob's collision groups.
    /// </summary>
    /// <param name="fraction">
    ///     Where along the face it hits, from one end of the box to the other: clear of the other boxes.
    /// </param>
    [TestCase("KsCrewVehicleInteriorDriverConsoleTank", "fix3", DirectionFlag.West, 0.5f)]
    [TestCase("KsCrewVehicleAmmoPortTankCannon", "fix2", DirectionFlag.North, 0.8f)]
    [TestCase("KsCrewVehicleAmmoPortTankCannon", "fix3", DirectionFlag.North, 0.95f)]
    public async Task WalkingIntoALedgeStopsAtItsEdge(string prototypeId, string fixtureName, DirectionFlag direction, float fraction)
    {
        var scene = await SpawnHullAsync(new Vector2(0f, 5f), Tank);

        var box = default(Box2);
        await Server.WaitAssertion(() =>
        {
            var boxes = HardBoxes(FindInCabin(scene, prototypeId));
            Assert.That(boxes, Contains.Key(fixtureName), "precondition: the piece has this ledge box, a mob bumps into it");
            box = boxes[fixtureName];
        });

        // Half a metre off its face, in line with the point along it, heading for it.
        var start = StartFacing(box, direction, 0.5f, fraction);
        var velocity = direction.AsDir().ToVec();

        var probe = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var physics = Server.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>();
            probe = SEntMan.SpawnAttachedTo(null, new Robust.Shared.Map.EntityCoordinates(scene.InteriorGrid, start));
            var body = SEntMan.EnsureComponent<PhysicsComponent>(probe);
            SEntMan.EnsureComponent<FixturesComponent>(probe);
            Server.System<Robust.Shared.Physics.Systems.FixtureSystem>().TryCreateFixture(probe,
                new PhysShapeCircle(ProbeRadius, Vector2.Zero), "probe", hard: true,
                collisionLayer: (int)CollisionGroup.MobLayer, collisionMask: (int)CollisionGroup.MobMask);
            physics.SetBodyType(probe, BodyType.Dynamic, body: body);
            physics.SetCanCollide(probe, true, body: body);
            // In the air and undamped: the floor's friction would stop it short of any ledge.
            physics.SetBodyStatus(probe, body, BodyStatus.InAir);
            physics.SetLinearDamping(probe, body, 0f);
            physics.SetLinearVelocity(probe, velocity * 2f, body: body);
        });
        await RunTicks(TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            var position = Transform.GetWorldPosition(probe);
            var (expected, reached) = StopAgainst(box, direction, ProbeRadius, position);
            Assert.That(reached, Is.EqualTo(expected).Within(0.02f),
                $"{prototypeId} {fixtureName} stops it at its face ({expected}), got {position}");
        });
    }

    /// <summary>
    ///     Each piece can be climbed onto, from beside it, and the climber ends up standing on it.
    /// </summary>
    [TestCase("KsCrewVehicleInteriorDriverConsoleTank", "fix1", DirectionFlag.East, 0.5f)]
    [TestCase("KsCrewVehicleAmmoPortTankCannon", "fix1", DirectionFlag.North, 0.9f)]
    public async Task EquipmentCanBeClimbedOnto(string prototypeId, string fixtureName, DirectionFlag direction, float fraction)
    {
        var scene = await SpawnHullAsync(new Vector2(0f, 5f), Tank);

        var piece = EntityUid.Invalid;
        var boxes = new Dictionary<string, Box2>();
        await Server.WaitAssertion(() =>
        {
            piece = FindInCabin(scene, prototypeId);
            boxes = HardBoxes(piece, CollisionGroup.AllMask);
            Assert.That(boxes, Contains.Key(fixtureName), "precondition: the piece has this hard box");
            Assert.That(SEntMan.HasComponent<ClimbableComponent>(piece), "precondition: it is climbable");
        });

        // Close enough to reach it, on its open side.
        await PlaceAsync(scene, StartFacing(boxes[fixtureName], direction, 0.5f, fraction));
        await Server.WaitAssertion(() =>
            Assert.That(SComp<ClimbingComponent>(SPlayer).IsClimbing, Is.False, "precondition: not yet climbing"));

        await Server.WaitPost(() =>
            Assert.That(SEntMan.System<ClimbSystem>().TryClimb(SPlayer, SPlayer, piece, out _), Is.True, "the climb starts"));
        await AwaitDoAfters();
        await RunTicks(TickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<ClimbingComponent>(SPlayer).IsClimbing, Is.True, "it climbed on");
            var position = Transform.GetWorldPosition(SPlayer);
            Assert.That(HardBoxes(piece).Values.Any(box => box.Contains(position)), Is.True,
                $"standing on it, in one of the boxes a mob bumps into: {position}");
        });
    }

    /// <summary>
    ///     With all the equipment solid, a mob coming in by the hatch can still walk to every seat and stand on the
    ///         hatch, and reach the racks, the loader and the breech: the equipment, the walls and every other solid piece
    ///         are obstacles to the mob's circle on a map of the cabin.
    /// </summary>
    [Test]
    public async Task EverySeatTheHatchTheRacksAndTheLoadersAreStillReachable()
    {
        var scene = await SpawnHullAsync(new Vector2(0f, 5f), Tank);

        await Server.WaitAssertion(() =>
        {
            var radius = MobRadius() - 0.01f;
            var solids = new List<Box2>();
            foreach (var candidate in SEntMan.AllEntities<FixturesComponent>())
            {
                if (InCabin(scene, candidate))
                    solids.AddRange(HardBoxes(candidate).Values);
            }

            Assert.That(solids, Has.Count.GreaterThan(20), "precondition: the walls and the equipment are solid");

            var hatch = SEntMan.AllEntities<KsCrewVehicleExitComponent>()
                .Single(candidate => InCabin(scene, candidate)).Owner;

            IEnumerable<EntityUid> OnGrid<T>() where T : IComponent => SEntMan.AllEntities<T>()
                .Where(candidate => InCabin(scene, candidate))
                .Select(candidate => candidate.Owner);

            // Seats and the hatch are walked onto; the rest only has to be within reach (well inside the range an
            //      interaction needs).
            var seats = OnGrid<StrapComponent>().ToList();
            var racks = OnGrid<StorageComponent>().ToList();
            var ports = OnGrid<KsCrewVehicleAmmoPortComponent>().ToList();
            Assert.That(seats, Is.Not.Empty, "precondition: the cabin has seats");
            Assert.That(racks, Is.Not.Empty, "precondition: the cabin has racks");
            Assert.That(ports, Contains.Item(FindInCabin(scene, Breech)), "precondition: the breech is among the ports");
            // Throws unless the console is in the cabin, and so among the solids.
            FindInCabin(scene, DriverConsole);

            var targets = new List<(EntityUid Uid, float Reach)> { (hatch, 0.3f) };
            targets.AddRange(seats.Select(seat => (seat, 0.3f)));
            targets.AddRange(racks.Select(rack => (rack, 1f)));
            targets.AddRange(ports.Select(port => (port, 1f)));

            var cabin = SComp<Robust.Shared.Map.Components.MapGridComponent>(scene.InteriorGrid).LocalAABB.Enlarged(1.5f);
            bool Blocked(Vector2 point)
            {
                foreach (var box in solids)
                {
                    var dx = Math.Max(Math.Max(box.Left - point.X, 0f), point.X - box.Right);
                    var dy = Math.Max(Math.Max(box.Bottom - point.Y, 0f), point.Y - box.Top);
                    if (dx * dx + dy * dy < radius * radius)
                        return true;
                }

                return false;
            }

            Vector2i CellOf(Vector2 point) => new((int)MathF.Round((point.X - cabin.Left) / CellSize), (int)MathF.Round((point.Y - cabin.Bottom) / CellSize));
            Vector2 PointOf(Vector2i cell) => new(cabin.Left + cell.X * CellSize, cabin.Bottom + cell.Y * CellSize);

            var start = CellOf(Transform.GetWorldPosition(hatch));
            Assert.That(Blocked(PointOf(start)), Is.False, "precondition: the hatch is open floor");

            var reached = new HashSet<Vector2i> { start };
            var frontier = new Queue<Vector2i>();
            frontier.Enqueue(start);
            var width = (int)MathF.Ceiling(cabin.Width / CellSize);
            var height = (int)MathF.Ceiling(cabin.Height / CellSize);
            while (frontier.Count > 0)
            {
                var cell = frontier.Dequeue();
                foreach (var step in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
                {
                    var next = cell + step;
                    if (next.X < 0 || next.Y < 0 || next.X > width || next.Y > height || reached.Contains(next) || Blocked(PointOf(next)))
                        continue;

                    reached.Add(next);
                    frontier.Enqueue(next);
                }
            }

            foreach (var (uid, reach) in targets)
            {
                var position = Transform.GetWorldPosition(uid);
                var nearest = reached.Min(cell => (PointOf(cell) - position).Length());
                Assert.That(nearest, Is.LessThanOrEqualTo(reach),
                    $"{SEntMan.ToPrettyString(uid)} at {position} can be walked to from the hatch (nearest standing point {nearest} away)");
            }
        });
    }
}
