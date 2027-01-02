#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Portal;
using Content.Server._KS14.Portal.Shuffle;
using Content.Shared._KS14.Portal;
using Content.Shared.Teleportation.Components;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Serilog.Events;

namespace Content.IntegrationTests.Tests._KS14.Portal.Shuffle;

/// <summary>
///     Links between doorways change over time, only where no player could notice.
/// </summary>
/// <remarks>
///     The rooms are a ring with no walls, as walls are ignored: centres <see cref="RoomSpacing"/> apart, a
///         doorway <see cref="DoorwayDistance"/> north of each with the room behind it, linked to the one as far
///         south of the next room, which has its room ahead.
/// </remarks>
[TestFixture]
[TestOf(typeof(KsPortalShuffleSystem))]
public sealed class KsPortalShuffleTest : GameTest
{
    private const float RoomSpacing = 24f;
    private const float DoorwayDistance = 4f;
    private const string DoorwayPrototype = "KsViewDoorway";
    private const string MobPrototype = "KsTestShuffleMob";

    /// <summary>
    ///     Longer than the half second in which portal viewers are brought up to date.
    /// </summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private const int TicksPerStep = 5;

    /// <summary>
    ///     Far more steps than any test's changes need, even with every other attempt finding nothing.
    /// </summary>
    private const int MaxSteps = 1500;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {MobPrototype}
  components:
  - type: Physics
    bodyType: Dynamic
    fixedRotation: true
    bodyStatus: InAir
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
";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private EntityUid _mapUid;
    private MapId _mapId;

    /// <summary>
    ///     By room, from 1: the doorway with the room behind it, and the one with the room ahead.
    /// </summary>
    private readonly Dictionary<int, (EntityUid North, EntityUid South)> _rooms = new();

    private static Vector2 RoomCentre(int room)
    {
        return new Vector2((room - 1) * RoomSpacing, 0f);
    }

    private async Task BuildRingAsync(int rooms)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        _mapUid = testMap.MapUid;
        _mapId = testMap.MapId;
        _rooms.Clear();

        await server.WaitPost(() =>
        {
            for (var room = 1; room <= rooms; room++)
            {
                _rooms[room] = (
                    SpawnDoorway(room, false, RoomCentre(room) + new Vector2(0f, DoorwayDistance)),
                    SpawnDoorway(room, true, RoomCentre(room) - new Vector2(0f, DoorwayDistance)));
            }

            var linkSystem = server.EntMan.System<KsPortalLinkSystem>();
            for (var room = 1; room <= rooms; room++)
                Assert.That(linkSystem.TryLinkExclusive(_rooms[room].North, _rooms[room % rooms + 1].South), Is.True);
        });
    }

    private EntityUid SpawnDoorway(int room, bool roomAhead, Vector2 position)
    {
        var entityManager = Pair.Server.EntMan;
        var doorwayUid = entityManager.Spawn(DoorwayPrototype, new MapCoordinates(position, _mapId));
        var doorwayComponent = entityManager.EnsureComponent<KsShuffledDoorwayComponent>(doorwayUid);
        doorwayComponent.Room = room;
        doorwayComponent.RoomAhead = roomAhead;
        return doorwayUid;
    }

    private async Task StartShufflingAsync(TimeSpan interval)
    {
        var server = Pair.Server;
        await server.WaitPost(() => server.EntMan.AddComponent(_mapUid,
            new KsPortalShuffleComponent { MinInterval = interval, MaxInterval = interval }));
    }

    private async Task<EntityUid> AttachPlayerAsync(Vector2 position)
    {
        var server = Pair.Server;
        EntityUid viewerUid = default;
        await server.WaitPost(() =>
        {
            viewerUid = server.EntMan.Spawn(null, new MapCoordinates(position, _mapId));
            server.EntMan.EnsureComponent<EyeComponent>(viewerUid);
            server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
        });

        return viewerUid;
    }

    /// <summary>
    ///     Everything the doorway is linked to.
    /// </summary>
    private string Partners(EntityUid doorwayUid)
    {
        var linkedComponent = Pair.Server.EntMan.GetComponent<LinkedEntityComponent>(doorwayUid);
        return string.Join(",", linkedComponent.LinkedEntities.Select(linkedUid => linkedUid.Id).Order());
    }

    private async Task<Dictionary<EntityUid, string>> SnapshotAsync()
    {
        var snapshot = new Dictionary<EntityUid, string>();
        await Pair.Server.WaitPost(() =>
        {
            foreach (var (north, south) in _rooms.Values)
            {
                snapshot[north] = Partners(north);
                snapshot[south] = Partners(south);
            }
        });

        return snapshot;
    }

    /// <summary>
    ///     Runs until <paramref name="done"/> says so, being told each time the links have changed, and before
    ///         every few ticks is given a turn.
    /// </summary>
    /// <returns>How many times the links changed.</returns>
    private async Task<int> RunAsync(Func<Dictionary<EntityUid, string>, int, bool> done, Func<int, Task>? eachStep = null, int maxSteps = MaxSteps)
    {
        var last = await SnapshotAsync();
        var changes = 0;

        for (var step = 0; step < maxSteps; step++)
        {
            if (eachStep != null)
                await eachStep(step);

            await Pair.RunTicksSync(TicksPerStep);

            var now = await SnapshotAsync();
            if (now.All(pair => last[pair.Key] == pair.Value))
                continue;

            last = now;
            changes++;
            if (done(now, changes))
                break;
        }

        return changes;
    }

    /// <summary>
    ///     Watches the links change <paramref name="wanted"/> times, with those of the doorways given never among
    ///         them.
    /// </summary>
    private async Task AssertChangesButNeverAsync(int wanted, params int[] stillRooms)
    {
        var before = await SnapshotAsync();
        var stillDoorways = stillRooms.SelectMany(room => new[] { _rooms[room].North, _rooms[room].South }).ToList();

        var changes = await RunAsync((now, count) =>
        {
            foreach (var doorwayUid in stillDoorways)
                Assert.That(now[doorwayUid], Is.EqualTo(before[doorwayUid]), $"A doorway someone could see was relinked (change {count}, doorway {doorwayUid}).");

            return count >= wanted;
        });

        Assert.That(changes, Is.EqualTo(wanted), "The links stopped changing, or never did.");
    }

    [Test]
    public async Task LinksChangeButNeverThoseOfTheRoomThePlayerIsIn()
    {
        await BuildRingAsync(5);
        await AttachPlayerAsync(RoomCentre(1));
        await StartShufflingAsync(Interval);

        await AssertChangesButNeverAsync(10, 1);
    }

    public enum Looking
    {
        Offset,
        Target,
        ViewSubscription,
    }

    [TestCase(Looking.Offset)]
    [TestCase(Looking.Target)]
    [TestCase(Looking.ViewSubscription)]
    public async Task ARoomSeenFromAfarKeepsItsLinks(Looking looking)
    {
        const int farRoom = 4;
        var server = Pair.Server;

        await BuildRingAsync(8);
        var playerUid = await AttachPlayerAsync(RoomCentre(1));

        await server.WaitPost(() =>
        {
            var cameraUid = server.EntMan.Spawn(null, new MapCoordinates(RoomCentre(farRoom), _mapId));
            var eyeSystem = server.EntMan.System<SharedEyeSystem>();

            if (looking == Looking.Offset)
                eyeSystem.SetOffset(playerUid, RoomCentre(farRoom) - RoomCentre(1));
            else if (looking == Looking.Target)
            {
                // SetTarget subscribes the player to the camera too; taken away, only the eye says it looks there.
                eyeSystem.SetTarget(playerUid, cameraUid);
                server.EntMan.System<ViewSubscriberSystem>().RemoveViewSubscriber(cameraUid, Pair.Player!);
            }
            else
            {
                server.EntMan.System<ViewSubscriberSystem>().AddViewSubscriber(cameraUid, Pair.Player!);
            }
        });

        await StartShufflingAsync(Interval);

        await AssertChangesButNeverAsync(15, 1, farRoom);
    }

    [Test]
    public async Task TheViewersThatStreamWhatIsThroughADoorwayDoNotCountAsEyes()
    {
        var server = Pair.Server;

        await BuildRingAsync(5);
        await AttachPlayerAsync(RoomCentre(1));
        await Pair.RunSeconds((float)Interval.TotalSeconds);

        await server.WaitAssertion(() => Assert.That(Pair.Player!.ViewSubscriptions, Is.Not.Empty,
            "precondition: the player should be sent what is through the doorways by them"));

        await StartShufflingAsync(Interval);

        await AssertChangesButNeverAsync(3, 1);
    }

    [TestCase(1f, false)]
    [TestCase(3f, true)]
    public async Task SomeoneAboutToCrossHoldsTheFarRoomToo(float fromDoorway, bool farRoomMayChange)
    {
        await BuildRingAsync(8);
        await AttachPlayerAsync(RoomCentre(1) + new Vector2(0f, DoorwayDistance - fromDoorway));
        await StartShufflingAsync(Interval);

        // The doorway beside the one the player would come out of.
        var watched = _rooms[2].North;
        var before = (await SnapshotAsync())[watched];
        var changed = false;

        var changes = await RunAsync((now, count) =>
        {
            changed |= now[watched] != before;
            return farRoomMayChange ? changed : count >= 15;
        });

        Assert.That(changes, Is.Not.Zero, "No link changed at all.");
        Assert.That(changed, Is.EqualTo(farRoomMayChange),
            $"The player is {fromDoorway} from a doorway; whether the other doorway of the room beyond changed was wrong.");
    }

    [Test]
    public async Task SomethingMovingByADoorwayHoldsItsLinkAndSomethingLyingThereDoesNot()
    {
        const float speed = 0.5f;
        var server = Pair.Server;

        await BuildRingAsync(8);
        await AttachPlayerAsync(RoomCentre(1));
        var watched = _rooms[3].North;

        // Beside the doorway's end, where it can go to and fro without going through.
        EntityUid mobUid = default;
        await server.WaitPost(() =>
        {
            mobUid = server.EntMan.Spawn(MobPrototype,
                new MapCoordinates(RoomCentre(3) + new Vector2(1.2f, DoorwayDistance + 0.5f), _mapId));
        });

        Task Move(float velocity)
        {
            return server.WaitPost(() =>
                server.EntMan.System<SharedPhysicsSystem>().SetLinearVelocity(mobUid, new Vector2(velocity, 0f)));
        }

        async Task AssertByTheDoorwayAsync()
        {
            await server.WaitAssertion(() =>
            {
                Assert.That(server.EntMan.TryGetComponent<KsPortalTravellerComponent>(mobUid, out var travellerComponent)
                            && Enumerable.Contains(travellerComponent.Sides.Keys, watched), Is.True,
                    "precondition: the doorway should be watching the mob");
            });
        }

        await Move(speed);
        await Pair.RunTicksSync(TicksPerStep);
        await AssertByTheDoorwayAsync();
        await StartShufflingAsync(Interval);

        var before = (await SnapshotAsync())[watched];
        var changes = await RunAsync(
            (now, count) =>
            {
                Assert.That(now[watched], Is.EqualTo(before), $"The doorway by a moving body was relinked (change {count}).");
                return count >= 10;
            },
            step => Move(step % 2 == 0 ? -speed : speed));

        Assert.That(changes, Is.EqualTo(10), "The other links stopped changing, or never did.");

        await Move(0f);
        await AssertByTheDoorwayAsync();

        var changed = false;
        await RunAsync((now, _) => changed = now[watched] != before);

        await AssertByTheDoorwayAsync();
        Assert.That(changed, Is.True, "A body lying by the doorway held its link for good.");
    }

    [Test]
    public async Task EveryDoorwayKeepsExactlyOnePartnerWhichLinksBack()
    {
        var server = Pair.Server;

        await BuildRingAsync(5);
        await AttachPlayerAsync(RoomCentre(1));
        await StartShufflingAsync(Interval);

        var changes = await RunAsync((now, count) =>
        {
            foreach (var (doorwayUid, partners) in now)
            {
                Assert.That(partners.Split(',').Length, Is.EqualTo(1), $"Doorway {doorwayUid} is linked to {partners} (change {count}).");
                var partnerUid = new EntityUid(int.Parse(partners));
                Assert.That(now[partnerUid], Is.EqualTo(doorwayUid.Id.ToString()), $"Doorway {partnerUid} does not link back (change {count}).");
            }

            return count >= 5;
        });

        Assert.That(changes, Is.EqualTo(5), "The links stopped changing, or never did.");
    }

    [Test]
    public async Task ALinkOfOneSideIsWarnedOfOnceAndHoldsNothingElseUp()
    {
        var server = Pair.Server;

        await BuildRingAsync(5);
        await AttachPlayerAsync(RoomCentre(1));

        EntityUid firstUid = default;
        EntityUid secondUid = default;
        await server.WaitPost(() =>
        {
            firstUid = SpawnDoorway(3, true, RoomCentre(3) + new Vector2(0f, 40f));
            secondUid = SpawnDoorway(4, true, RoomCentre(4) + new Vector2(0f, 40f));
            Assert.That(server.EntMan.System<KsPortalLinkSystem>().TryLinkExclusive(firstUid, secondUid), Is.True);
        });

        var warnings = new WarningCounter();
        var sawmill = server.ResolveDependency<ILogManager>().GetSawmill("system.ks_portal_shuffle");
        sawmill.AddHandler(warnings);
        try
        {
            await StartShufflingAsync(Interval);
            await AssertChangesButNeverAsync(5, 1);
        }
        finally
        {
            sawmill.RemoveHandler(warnings);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(Partners(firstUid), Is.EqualTo(secondUid.Id.ToString()), "the one-sided link was changed");
            Assert.That(warnings.Count, Is.EqualTo(1), "the one-sided link should be warned of once for the map");
        });
    }

    private sealed class WarningCounter : ILogHandler
    {
        public int Count;

        public void Log(string sawmillName, LogEvent message)
        {
            if (message.Level == LogEventLevel.Warning)
                Interlocked.Increment(ref Count);
        }
    }

    [Test]
    public async Task AFixedLinkIsNeverChanged()
    {
        var server = Pair.Server;

        await BuildRingAsync(8);
        await AttachPlayerAsync(RoomCentre(1));

        // The link from room 4 to room 5, marked at one end only.
        var fixedUid = _rooms[4].North;
        await server.WaitPost(() => server.EntMan.GetComponent<KsShuffledDoorwayComponent>(fixedUid).Fixed = true);
        var before = (await SnapshotAsync())[fixedUid];
        await StartShufflingAsync(Interval);

        var changes = await RunAsync((now, count) =>
        {
            Assert.That(now[fixedUid], Is.EqualTo(before), $"The fixed link was changed (change {count}).");
            return count >= 10;
        });

        Assert.That(changes, Is.EqualTo(10), "The other links stopped changing, or never did.");
    }

    /// <summary>
    ///     Several intervals and retries, in which a shuffle would have happened if one were going to.
    /// </summary>
    private async Task AssertStaysAsync()
    {
        const int steps = 100;
        var changes = await RunAsync((_, _) => true, maxSteps: steps);
        Assert.That(changes, Is.Zero, "The links changed.");
    }

    [Test]
    public async Task APausedMapKeepsItsLinks()
    {
        var server = Pair.Server;

        await BuildRingAsync(5);
        await AttachPlayerAsync(RoomCentre(1));
        await server.WaitPost(() => server.EntMan.System<SharedMapSystem>().SetPaused(_mapUid, true));
        await StartShufflingAsync(Interval);

        await AssertStaysAsync();

        await server.WaitPost(() => server.EntMan.System<SharedMapSystem>().SetPaused(_mapUid, false));
        Assert.That(await RunAsync((_, _) => true), Is.EqualTo(1), "control: unpaused, the links should change");
    }

    [Test]
    public async Task AMapNobodySeesKeepsItsLinks()
    {
        await BuildRingAsync(5);
        await StartShufflingAsync(Interval);

        await AssertStaysAsync();

        await AttachPlayerAsync(RoomCentre(1));
        Assert.That(await RunAsync((_, _) => true), Is.EqualTo(1), "control: with a player there, the links should change");
    }

    [Test]
    public async Task TheTimeLeftBeforeAShuffleIsKeptAcrossAPause()
    {
        var server = Pair.Server;
        var gameTiming = server.ResolveDependency<IGameTiming>();

        await BuildRingAsync(5);
        await StartShufflingAsync(TimeSpan.FromMinutes(5));

        TimeSpan Left()
        {
            return server.EntMan.GetComponent<KsPortalShuffleComponent>(_mapUid).NextShuffle - gameTiming.CurTime;
        }

        TimeSpan before = default;
        await server.WaitPost(() =>
        {
            before = Left();
            server.EntMan.System<SharedMapSystem>().SetPaused(_mapUid, true);
        });

        await Pair.RunSeconds(10f);
        await server.WaitPost(() => server.EntMan.System<SharedMapSystem>().SetPaused(_mapUid, false));

        await server.WaitAssertion(() => Assert.That(Left().TotalSeconds, Is.EqualTo(before.TotalSeconds).Within(1d),
            "The time spent paused came off the time left."));
    }
}
