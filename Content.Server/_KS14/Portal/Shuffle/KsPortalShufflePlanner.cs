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
///         reach every other, and something changes. A link that isn't such a pairing to begin with keeps its link.
/// </summary>
public static class KsPortalShufflePlanner
{
    /// <summary>
    ///     How many random sets of links are tried before giving up.
    /// </summary>
    private const int MaxAttempts = 16;

    /// <summary>
    ///     Whether a link joins a doorway with its room ahead to one of the same width with its room behind. One
    ///         that doesn't is never changed, as its ends would leave others with nothing to be linked to.
    /// </summary>
    public static bool IsPairing(KsShuffleLink link)
    {
        return link.First.RoomAhead != link.Second.RoomAhead
               && MathHelper.CloseTo(link.First.Width, link.Second.Width);
    }

    /// <param name="links">Every link, which is what has to keep the rooms connected.</param>
    /// <param name="quietLinks">Those of <paramref name="links"/> that may be changed.</param>
    /// <param name="newLinks">What replaces those of <paramref name="quietLinks"/> that are pairings.</param>
    public static bool TryPlan(
        IReadOnlyList<KsShuffleLink> links,
        IReadOnlyList<KsShuffleLink> quietLinks,
        IRobustRandom random,
        [NotNullWhen(true)] out List<KsShuffleLink>? newLinks)
    {
        newLinks = null;

        var replaced = quietLinks.Where(IsPairing).ToList();
        var widthGroups = GroupByWidth(replaced);
        var untouched = links.Except(replaced).ToList();
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var candidate = new List<KsShuffleLink>(replaced.Count);
            foreach (var (_, behind, ahead) in widthGroups)
            {
                random.Shuffle(ahead);
                candidate.AddRange(behind.Zip(ahead, (first, second) => new KsShuffleLink(first, second)));
            }

            if (!IsAllowed(candidate, replaced, untouched))
                continue;

            newLinks = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     The ends of the links by width and then by side. Only ends of one group can be linked, so shuffling
    ///         within it never makes a set of links that the widths rule out.
    /// </summary>
    private static List<(float Width, List<KsShuffleDoorway> Behind, List<KsShuffleDoorway> Ahead)> GroupByWidth(
        List<KsShuffleLink> pairings)
    {
        var groups = new List<(float Width, List<KsShuffleDoorway> Behind, List<KsShuffleDoorway> Ahead)>();
        foreach (var link in pairings)
        {
            var index = groups.FindIndex(group => MathHelper.CloseTo(group.Width, link.First.Width));
            if (index < 0)
            {
                index = groups.Count;
                groups.Add((link.First.Width, [], []));
            }

            var (behind, ahead) = link.First.RoomAhead ? (link.Second, link.First) : (link.First, link.Second);
            groups[index].Behind.Add(behind);
            groups[index].Ahead.Add(ahead);
        }

        return groups;
    }

    private static bool IsAllowed(
        List<KsShuffleLink> candidate,
        IReadOnlyList<KsShuffleLink> replaced,
        List<KsShuffleLink> untouched)
    {
        return candidate.All(link => link.First.Room != link.Second.Room)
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
