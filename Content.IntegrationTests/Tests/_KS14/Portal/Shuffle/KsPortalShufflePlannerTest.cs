#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Portal.Shuffle;
using Robust.Shared.GameObjects;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests._KS14.Portal.Shuffle;

/// <summary>
///     The rules every new set of doorway links obeys. A ring of rooms here has two doorways to a room: one with
///         the room behind it, linked to the next room's one with the room ahead.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPortalShufflePlanner))]
public sealed class KsPortalShufflePlannerTest
{
    private const int Seeds = 1000;

    private static KsShuffleDoorway Behind(int room, float width = 1f)
    {
        return new KsShuffleDoorway(new EntityUid(room * 10 + 1), room, false, width);
    }

    private static KsShuffleDoorway Ahead(int room, float width = 1f)
    {
        return new KsShuffleDoorway(new EntityUid(room * 10 + 2), room, true, width);
    }

    private static List<KsShuffleLink> Ring(int rooms)
    {
        return Enumerable.Range(1, rooms).Select(room => new KsShuffleLink(Behind(room), Ahead(room % rooms + 1))).ToList();
    }

    /// <summary>
    ///     Every plan over the seeds, as the links there would be after it.
    /// </summary>
    private static IEnumerable<(int Seed, List<KsShuffleLink> Planned, List<KsShuffleLink> After)> Plans(
        List<KsShuffleLink> links,
        List<KsShuffleLink> quietLinks)
    {
        for (var seed = 0; seed < Seeds; seed++)
        {
            var random = new RobustRandom();
            random.SetSeed(seed);

            if (KsPortalShufflePlanner.TryPlan(links, quietLinks, random, out var planned))
                yield return (seed, planned, links.Except(quietLinks).Concat(planned).ToList());
        }
    }

    private static bool IsConnected(List<KsShuffleLink> links)
    {
        var rooms = links.SelectMany(link => new[] { link.First.Room, link.Second.Room }).ToHashSet();
        var reached = new HashSet<int> { rooms.First() };
        for (var step = 0; step < rooms.Count; step++)
        {
            foreach (var link in links)
            {
                if (reached.Contains(link.First.Room) || reached.Contains(link.Second.Room))
                    reached.UnionWith(new[] { link.First.Room, link.Second.Room });
            }
        }

        return reached.SetEquals(rooms);
    }

    private static string Describe(List<KsShuffleLink> links)
    {
        return string.Join(", ", links.Select(link => $"{link.First.Uid}(room {link.First.Room})-{link.Second.Uid}(room {link.Second.Room})"));
    }

    [Test]
    public void EveryPlanKeepsTheRoomsConnected()
    {
        var ring = Ring(5);
        var plans = 0;

        foreach (var (seed, planned, after) in Plans(ring, ring))
        {
            plans++;
            Assert.That(IsConnected(after), Is.True, $"Seed {seed} cuts the rooms apart: {Describe(after)}");
            Assert.That(planned, Is.Not.EquivalentTo(ring), $"Seed {seed} changes nothing.");
        }

        Assert.That(plans, Is.Not.Zero, "No seed gave a plan.");
    }

    [Test]
    public void ThreeQuietLinksCanBeRearranged()
    {
        var ring = Ring(5);

        Assert.That(Plans(ring, ring.GetRange(1, 3)).Any(), Is.True,
            "No seed rearranged three links, the fewest of a ring that can be.");
    }

    [Test]
    public void ALinkJoinsADoorwayWithItsRoomAheadToOneWithItBehind()
    {
        // Which end of a link is listed first says nothing about its side.
        var ring = Ring(5).Select((link, i) => i % 2 == 0 ? link : new KsShuffleLink(link.Second, link.First)).ToList();
        var plans = 0;

        foreach (var (seed, planned, _) in Plans(ring, ring))
        {
            plans++;
            Assert.That(planned.All(link => link.First.RoomAhead != link.Second.RoomAhead), Is.True,
                $"Seed {seed} links two doorways of one side: {Describe(planned)}");
        }

        Assert.That(plans, Is.Not.Zero, "No seed gave a plan.");
    }

    [Test]
    public void OnlyDoorwaysOfOneWidthAreLinked()
    {
        // The links out of rooms 1 and 3 are two wide.
        var ring = new List<KsShuffleLink>
        {
            new(Behind(1, 2f), Ahead(2, 2f)),
            new(Behind(2), Ahead(3)),
            new(Behind(3, 2f), Ahead(4, 2f)),
            new(Behind(4), Ahead(5)),
            new(Behind(5), Ahead(1)),
        };
        var plans = 0;

        foreach (var (seed, planned, _) in Plans(ring, ring))
        {
            plans++;
            Assert.That(planned.All(link => link.First.Width == link.Second.Width), Is.True,
                $"Seed {seed} links doorways of different widths: {Describe(planned)}");
        }

        Assert.That(plans, Is.Not.Zero, "No seed gave a plan.");
    }

    [Test]
    public void ManyLinksOfTwoWidthsStillShuffle()
    {
        const int rooms = 10;
        var ring = Enumerable.Range(1, rooms)
            .Select(room => new KsShuffleLink(Behind(room, 1 + room % 2), Ahead(room % rooms + 1, 1 + room % 2)))
            .ToList();

        var plans = Plans(ring, ring).Count();

        // Picking partners without regard to width succeeds for about one seed in sixteen here.
        Assert.That(plans, Is.GreaterThan(Seeds / 2), $"Only {plans} of {Seeds} seeds gave a plan.");
    }

    [Test]
    public void ALinkThatIsNoPairingIsLeftAloneAndTheRestChange()
    {
        var ring = Ring(5);
        var oneSided = new KsShuffleLink(
            new KsShuffleDoorway(new EntityUid(100), 1, true, 1f), new KsShuffleDoorway(new EntityUid(101), 2, true, 1f));
        var twoWidths = new KsShuffleLink(
            new KsShuffleDoorway(new EntityUid(102), 2, false, 1f), new KsShuffleDoorway(new EntityUid(103), 3, true, 2f));
        var links = ring.Append(oneSided).Append(twoWidths).ToList();
        var plans = 0;

        var leftAlone = new[] { oneSided.First, oneSided.Second, twoWidths.First, twoWidths.Second };
        foreach (var (seed, planned, _) in Plans(links, links))
        {
            plans++;
            Assert.That(planned.SelectMany(link => new[] { link.First, link.Second }).Intersect(leftAlone), Is.Empty,
                $"Seed {seed} relinks a link that is no pairing: {Describe(planned)}");
            Assert.That(planned, Has.Count.EqualTo(ring.Count), $"Seed {seed}: {Describe(planned)}");
        }

        Assert.That(plans, Is.Not.Zero, "No seed gave a plan.");
    }

    [Test]
    public void NoDoorwayIsLinkedIntoItsOwnRoom()
    {
        // Fixed links hold the three rooms together, so that a link within one room would cut nothing off.
        var ring = Ring(3);
        var links = ring.Concat(new[]
        {
            new KsShuffleLink(new KsShuffleDoorway(new EntityUid(100), 1, false, 1f), new KsShuffleDoorway(new EntityUid(101), 2, true, 1f), true),
            new KsShuffleLink(new KsShuffleDoorway(new EntityUid(102), 2, false, 1f), new KsShuffleDoorway(new EntityUid(103), 3, true, 1f), true),
        }).ToList();
        var plans = 0;

        foreach (var (seed, planned, _) in Plans(links, ring))
        {
            plans++;
            Assert.That(planned.All(link => link.First.Room != link.Second.Room), Is.True,
                $"Seed {seed} links a room to itself: {Describe(planned)}");
        }

        Assert.That(plans, Is.Not.Zero, "No seed gave a plan.");
    }

    [Test]
    public async Task TwoQuietLinksOfARingOfFourGiveNoPlanAndItReturns()
    {
        var ring = Ring(4);
        var search = Task.Run(() => Plans(ring, new List<KsShuffleLink> { ring[0], ring[2] }).Count());

        // A thousand bounded searches take milliseconds; this only has to tell them from an endless one.
        var first = await Task.WhenAny(search, Task.Delay(TimeSpan.FromSeconds(60)));
        Assert.That(first, Is.SameAs(search), "The search for a plan never gave up.");
        Assert.That(await search, Is.Zero, "Swapping these two links cuts the ring in two, yet it was planned.");
    }
}
