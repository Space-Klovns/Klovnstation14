namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     How recently something must have been seen to count as tracked now, rather than remembered. Relayed knowledge
///         arrives up to one tick per hop late, so it's given that much longer.
/// </summary>
public readonly record struct KsLiveWindow(TimeSpan CurTime, TimeSpan TickInterval, int Ticks)
{
    /// <summary>
    ///     Whether the contact is a live track. Goes by the hops of its freshest source, so a stale one of our own
    ///         can't shrink the window of a live relay.
    /// </summary>
    public bool IsLive(KsContactRecord record)
    {
        var freshestHops = 0;
        var freshestSeen = TimeSpan.MinValue;

        foreach (var source in record.Sources.Values)
        {
            if (source.LastSeen <= freshestSeen)
                continue;

            freshestSeen = source.LastSeen;
            freshestHops = source.Hops;
        }

        return IsLive(record.LastSeen, freshestHops);
    }

    /// <summary>
    ///     Whether this one source still sees the contact.
    /// </summary>
    public bool IsLive(KsSourceRecord source)
    {
        return IsLive(source.LastSeen, source.Hops);
    }

    /// <summary>
    ///     How many sources still see the contact.
    /// </summary>
    public int CountLiveSources(KsContactRecord record)
    {
        var count = 0;
        foreach (var source in record.Sources.Values)
        {
            if (IsLive(source))
                count++;
        }

        return count;
    }

    private bool IsLive(TimeSpan lastSeen, int hops)
    {
        return CurTime - lastSeen <= TickInterval * (Ticks + hops);
    }
}
