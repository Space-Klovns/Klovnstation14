using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Portal.Shuffle;

/// <summary>
///     One end of a link, as <see cref="KsPortalShufflePlanner"/> sees it. The fields are those of
///         <see cref="KsShuffledDoorwayComponent"/>, and the doorway's width.
/// </summary>
public readonly record struct KsShuffleDoorway(EntityUid Uid, int Room, bool RoomAhead, float Width);

/// <summary>
///     Two doorways linked to each other. A fixed one keeps its link.
/// </summary>
public readonly record struct KsShuffleLink(KsShuffleDoorway First, KsShuffleDoorway Second, bool Fixed = false);

/// <summary>
///     Picks new links between doorways: every doorway keeps exactly one partner, each link joins a doorway with
///         its room ahead to one of the same width with its room behind, in another room, every room can still
///         reach every other, and something changes.
/// </summary>
public static class KsPortalShufflePlanner
{
    /// <summary>
    ///     How many random sets of links are tried before giving up.
    /// </summary>
    private const int MaxAttempts = 16;

    /// <param name="links">Every link, which is what has to keep the rooms connected.</param>
    /// <param name="quietLinks">Those of <paramref name="links"/> that may be changed.</param>
    /// <param name="newLinks">What replaces <paramref name="quietLinks"/>.</param>
    public static bool TryPlan(
        IReadOnlyList<KsShuffleLink> links,
        IReadOnlyList<KsShuffleLink> quietLinks,
        IRobustRandom random,
        [NotNullWhen(true)] out List<KsShuffleLink>? newLinks)
    {
        newLinks = null;

        // Splitting the ends by side is what gives every new link one of each.
        var ends = quietLinks.SelectMany(link => new[] { link.First, link.Second }).ToList();
        var behind = ends.Where(doorway => !doorway.RoomAhead).ToList();
        var ahead = ends.Where(doorway => doorway.RoomAhead).ToList();
        if (behind.Count != ahead.Count)
            return false;

        var untouched = links.Except(quietLinks).ToList();
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            random.Shuffle(ahead);
            var candidate = behind.Zip(ahead, (first, second) => new KsShuffleLink(first, second)).ToList();
            if (!IsAllowed(candidate, quietLinks, untouched))
                continue;

            newLinks = candidate;
            return true;
        }

        return false;
    }

    private static bool IsAllowed(
        List<KsShuffleLink> candidate,
        IReadOnlyList<KsShuffleLink> replaced,
        List<KsShuffleLink> untouched)
    {
        return candidate.All(link => MathHelper.CloseTo(link.First.Width, link.Second.Width))
               && candidate.All(link => link.First.Room != link.Second.Room)
               && candidate.Any(link => !replaced.Any(old => JoinsSameDoorways(link, old)))
               && AreRoomsConnected(untouched.Concat(candidate));
    }

    private static bool JoinsSameDoorways(KsShuffleLink link, KsShuffleLink other)
    {
        return link.First.Uid == other.First.Uid && link.Second.Uid == other.Second.Uid
               || link.First.Uid == other.Second.Uid && link.Second.Uid == other.First.Uid;
    }

    /// <summary>
    ///     Whether every room named by a link can be reached from every other. Links lead both ways, so this also
    ///         means no room is one there is no way back from.
    /// </summary>
    private static bool AreRoomsConnected(IEnumerable<KsShuffleLink> links)
    {
        var neighbours = new Dictionary<int, List<int>>();
        foreach (var link in links)
        {
            neighbours.GetOrNew(link.First.Room).Add(link.Second.Room);
            neighbours.GetOrNew(link.Second.Room).Add(link.First.Room);
        }

        if (neighbours.Count == 0)
            return true;

        var start = neighbours.Keys.First();
        var reached = new HashSet<int> { start };
        var pending = new Stack<int>();
        pending.Push(start);

        while (pending.TryPop(out var room))
        {
            foreach (var neighbour in neighbours[room])
            {
                if (reached.Add(neighbour))
                    pending.Push(neighbour);
            }
        }

        return reached.Count == neighbours.Count;
    }
}
