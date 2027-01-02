#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Portal.Shuffle;
using Content.Server._KS14.Speczones;
using Content.Shared._KS14.CCVar;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Teleportation.Components;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Portal.Shuffle;

/// <summary>
///     The greybox of rooms joined by shuffled doorways, walked.
/// </summary>
/// <remarks>
///     Every room has a doorway in its north wall and one in its south wall, and starts with the north one leading
///         into the next room.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsPortalShuffleSystem))]
public sealed class KsPortalShuffleMapTest : GameTest
{
    private const string MapPath = "/Maps/Test/_KS14/portal_shuffle_test.yml";
    private const int RoomCount = 5;

    private const int TicksPerStep = 3;

    /// <summary>
    ///     Far longer than any walk or shuffle here takes.
    /// </summary>
    private const int MaxSteps = 2000;

    private static readonly EntProtoId Human = "MobHuman";

    private readonly ProtoId<SpeczonePrototype> _speczone = "KsTestShuffleSpeczone";

    /// <summary>
    ///     Not <c>[TestPrototypes]</c>, for the reason given on <c>KsSpeczoneTest</c>'s own.
    /// </summary>
    private const string SpeczonePrototypes = $@"
- type: speczone
  id: KsTestShuffleSpeczone
  mapPath: {MapPath}
";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = true };

    private EntityUid _mapUid;

    /// <summary>
    ///     By room and <see cref="KsShuffledDoorwayComponent.RoomAhead"/>.
    /// </summary>
    private readonly Dictionary<(int Room, bool RoomAhead), EntityUid> _doorways = new();

    private async Task LoadMapAsync()
    {
        await Server.WaitPost(() =>
        {
            var loaded = SEntMan.System<MapLoaderSystem>().TryLoadMap(new ResPath(MapPath), out var map, out _,
                DeserializationOptions.Default with { InitializeMaps = true });
            Assert.That(loaded, Is.True, "the greybox did not load");

            _mapUid = map!.Value.Owner;
            SEntMan.System<SharedMapSystem>().SetPaused(_mapUid, false);
            FindDoorways();
        });
        await Pair.RunTicksSync(5);
    }

    private void FindDoorways()
    {
        _doorways.Clear();
        var query = SEntMan.AllEntityQueryEnumerator<KsShuffledDoorwayComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var doorwayComponent, out var transformComponent))
        {
            if (transformComponent.MapUid == _mapUid)
                _doorways.Add((doorwayComponent.Room, doorwayComponent.RoomAhead), uid);
        }

        Assert.That(_doorways, Has.Count.EqualTo(RoomCount * 2), "precondition: two doorways in each room");
    }

    private Vector2 Position(EntityUid uid)
    {
        return SEntMan.System<TransformSystem>().GetWorldPosition(uid);
    }

    /// <summary>
    ///     Midway between the room's two doorways.
    /// </summary>
    private Vector2 RoomCentre(int room)
    {
        return (Position(_doorways[(room, false)]) + Position(_doorways[(room, true)])) / 2f;
    }

    private int RoomAt(Vector2 position)
    {
        return Enumerable.Range(1, RoomCount).MinBy(room => Vector2.DistanceSquared(position, RoomCentre(room)));
    }

    private EntityUid Partner(EntityUid doorwayUid)
    {
        return SEntMan.GetComponent<LinkedEntityComponent>(doorwayUid).LinkedEntities.Single();
    }

    private void AssertOnFloor(EntityUid uid)
    {
        var transformComponent = SEntMan.GetComponent<TransformComponent>(uid);
        var grid = SEntMan.GetComponent<MapGridComponent>(transformComponent.GridUid ?? EntityUid.Invalid);
        var tile = SEntMan.System<SharedMapSystem>().GetTileRef(transformComponent.GridUid!.Value, grid, transformComponent.Coordinates);
        Assert.That(tile.Tile.IsEmpty, Is.False, $"No floor at {Position(uid)}.");
    }

    private void Hold(EntityUid mobUid, Direction direction, bool held)
    {
        var mover = new Entity<InputMoverComponent>(mobUid, SEntMan.GetComponent<InputMoverComponent>(mobUid));
        SEntMan.System<SharedMoverController>().SetVelocityDirection(mover, direction, subTick: 0, enabled: held);
    }

    /// <summary>
    ///     Holds a direction until <paramref name="done"/>, which is asked on the server every few ticks.
    /// </summary>
    private async Task WalkAsync(EntityUid mobUid, Direction direction, Func<bool> done)
    {
        await Server.WaitPost(() => Hold(mobUid, direction, true));

        var finished = false;
        for (var step = 0; step < MaxSteps && !finished; step++)
        {
            await Pair.RunTicksSync(TicksPerStep);
            await Server.WaitAssertion(() => finished = done());
        }

        await Server.WaitPost(() => Hold(mobUid, direction, false));
        Vector2 position = default;
        await Server.WaitPost(() => position = Position(mobUid));
        Assert.That(finished, Is.True, $"Walking {direction} never got there; the walker stopped at {position}.");
    }

    private async Task<EntityUid> SpawnHumanAsync(Vector2 position)
    {
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.Spawn(Human,
            new MapCoordinates(position, SEntMan.GetComponent<TransformComponent>(_mapUid).MapID)));
        await Pair.RunTicksSync(5);
        return uid;
    }

    /// <summary>
    ///     Shortens the map's shuffle interval, waits for the doorway's link to change, and stops the shuffling.
    /// </summary>
    private async Task ShuffleUntilRelinkedAsync(EntityUid doorwayUid)
    {
        EntityUid before = default;
        await Server.WaitPost(() =>
        {
            var mapComponent = SEntMan.GetComponent<KsPortalShuffleComponent>(_mapUid);
            var margin = mapComponent.Margin;
            var crossingLead = mapComponent.CrossingLead;
            SEntMan.RemoveComponent<KsPortalShuffleComponent>(_mapUid);

            before = Partner(doorwayUid);
            var interval = TimeSpan.FromSeconds(1);
            SEntMan.AddComponent(_mapUid, new KsPortalShuffleComponent
            {
                MinInterval = interval,
                MaxInterval = interval,
                Margin = margin,
                CrossingLead = crossingLead,
            });
        });

        var relinked = false;
        for (var step = 0; step < MaxSteps && !relinked; step++)
        {
            await Pair.RunTicksSync(TicksPerStep);
            await Server.WaitPost(() =>
            {
                relinked = Partner(doorwayUid) != before;
                if (relinked)
                    SEntMan.RemoveComponent<KsPortalShuffleComponent>(_mapUid);
            });
        }

        Assert.That(relinked, Is.True, "The links never changed.");
    }

    [Test]
    public async Task AfterAShuffleWalkingThroughADoorwayLandsInsideTheNewPartnersRoom()
    {
        await LoadMapAsync();

        // Someone to not be noticed by, in room 1.
        await Server.WaitPost(() =>
        {
            var viewerUid = SEntMan.Spawn(null,
                new MapCoordinates(RoomCentre(1), SEntMan.GetComponent<TransformComponent>(_mapUid).MapID));
            SEntMan.EnsureComponent<EyeComponent>(viewerUid);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewerUid);
        });

        await ShuffleUntilRelinkedAsync(_doorways[(2, false)]);

        // The north doorways of the rooms away from the viewer's, whose links may all have changed.
        for (var room = 2; room < RoomCount; room++)
        {
            Vector2 start = default;
            EntityUid doorwayUid = default;
            await Server.WaitPost(() =>
            {
                doorwayUid = _doorways[(room, false)];
                start = Position(doorwayUid) - new Vector2(0f, 1.5f);
            });

            var mobUid = await SpawnHumanAsync(start);
            await WalkAsync(mobUid, Direction.North, () => Vector2.Distance(Position(mobUid), start) > 5f);
            await Pair.RunTicksSync(15);

            await Server.WaitAssertion(() =>
            {
                var partnerUid = Partner(doorwayUid);
                var partnerRoom = SEntMan.GetComponent<KsShuffledDoorwayComponent>(partnerUid).Room;
                var partnerPosition = Position(partnerUid);
                var position = Position(mobUid);
                var intoRoom = Math.Sign(RoomCentre(partnerRoom).Y - partnerPosition.Y);

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(RoomAt(position), Is.EqualTo(partnerRoom), $"Through room {room}'s doorway, to {position}.");
                    Assert.That((position.Y - partnerPosition.Y) * intoRoom, Is.GreaterThan(0f),
                        $"Through room {room}'s doorway, and out behind its partner in room {partnerRoom}, at {position}.");
                    Assert.That(position.X, Is.EqualTo(partnerPosition.X).Within(0.5f));
                }

                AssertOnFloor(mobUid);
                SEntMan.DeleteEntity(mobUid);
            });
        }
    }

    [Test]
    public async Task APullIsKeptThroughADoorway()
    {
        await LoadMapAsync();

        Vector2 centre = default;
        await Server.WaitPost(() => centre = RoomCentre(1));
        var pullerUid = await SpawnHumanAsync(centre);
        var bodyUid = await SpawnHumanAsync(centre - new Vector2(0f, 1f));

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(pullerUid, bodyUid), Is.True, "precondition: the pull starts"));

        await WalkAsync(pullerUid, Direction.North, () => RoomAt(Position(pullerUid)) == 2);
        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SEntMan.GetComponent<PullerComponent>(pullerUid).Pulling, Is.EqualTo(bodyUid), "The doorway broke the pull.");
                Assert.That(RoomAt(Position(bodyUid)), Is.EqualTo(2), "The pulled body was left behind.");
            }
        });
    }

    [Test]
    public async Task SomeoneInsertedIntoTheSpeczoneCanWalkEveryRoom()
    {
        await OverrideCVar(Side.Server, KsCCVars.SpeczonesEnabled, true);
        await Server.WaitPost(() =>
        {
            var changes = new Dictionary<Type, HashSet<string>>();
            SProtoMan.LoadString(SpeczonePrototypes, overwrite: true, changed: changes);
            SProtoMan.ResolveResults();

            // Resolving makes every prototype anew, and the construction graphs' actions are only given their systems
            //      again by a reload event. The speaker runs such an action as the zone's map loads.
            SProtoMan.ReloadPrototypes(new Dictionary<Type, HashSet<string>>());
            SProtoMan.ReloadPrototypes(changes);
        });
        await Pair.RunTicksSync(5);

        var testMap = await Pair.CreateTestMap();
        EntityUid playerUid = default;
        await Server.WaitAssertion(() =>
        {
            var speczoneSystem = SEntMan.System<SpeczoneSystem>();
            playerUid = SEntMan.Spawn(Human, testMap.MapCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, playerUid);
            Assert.That(speczoneSystem.TryInsertIntoSpeczone(playerUid, _speczone, out _), Is.True);
            Assert.That(speczoneSystem.TryGetSpeczoneEntity(_speczone, out var speczone), Is.True);

            _mapUid = speczone.Owner;
            FindDoorways();

            // So that the way round stays the one the map starts with, however long the walk takes.
            Assert.That(SEntMan.RemoveComponent<KsPortalShuffleComponent>(_mapUid), Is.True, "the map shuffles its doorways");
        });
        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            Assert.That(RoomAt(Position(playerUid)), Is.EqualTo(1), "the entry is in room 1");
            var air = SEntMan.System<Content.Server.Atmos.EntitySystems.AtmosphereSystem>().GetContainingMixture(playerUid);
            Assert.That(air?.Pressure, Is.GreaterThan(50f), "there is no air to breathe");
        });

        // North all the way round the ring, then south all the way back, which goes through every doorway.
        foreach (var direction in new[] { Direction.North, Direction.South })
        {
            var room = 1;
            var crossings = 0;
            var visited = new HashSet<int> { room };

            await WalkAsync(playerUid, direction, () =>
            {
                AssertOnFloor(playerUid);

                var now = RoomAt(Position(playerUid));
                if (now == room)
                    return false;

                room = now;
                visited.Add(room);
                return ++crossings == RoomCount;
            });

            await Pair.RunTicksSync(15);
            Assert.That(visited, Has.Count.EqualTo(RoomCount), $"Walking {direction} did not go through every room.");
            Assert.That(room, Is.EqualTo(1), $"Walking {direction} did not come back round to room 1.");
        }
    }
}
