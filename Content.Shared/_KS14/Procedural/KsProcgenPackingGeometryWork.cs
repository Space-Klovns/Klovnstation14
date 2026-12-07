using System.Threading;

namespace Content.Shared._KS14.Procedural;

/// <summary>One packing advance's admitted geometry visits, ordering and rollback reservations.</summary>
internal sealed class KsProcgenPackingGeometryWork(int maximum, CancellationToken cancellationToken)
{
    internal int Used { get; private set; }
    internal bool Exhausted { get; private set; }
    internal CancellationToken CancellationToken => cancellationToken;
    internal bool Spend() => Reserve(1);

    internal bool Reserve(long units)
    {
        if (cancellationToken.IsCancellationRequested || Exhausted) return false;
        if (units < 0 || units > maximum - Used) { Exhausted = true; return false; }
        Used += (int) units;
        return true;
    }

    internal bool Ordering(int count) => Reserve(OrderingCost(count));

    internal static long OrderingCost(int count)
    {
        var levels = 0;
        for (var width = 1L; width < count; width *= 2) levels++;
        return (long) count * (4L * levels + 4);
    }
}
