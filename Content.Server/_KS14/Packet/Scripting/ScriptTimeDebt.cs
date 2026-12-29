namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// The time that scripts took and that their share of the server's time hasn't made up for yet.
/// </summary>
public sealed class ScriptTimeDebt
{
    /// <summary>
    /// The most there can be. Beyond it, scripts wouldn't slow down any more, but only stand still for longer.
    /// </summary>
    private static readonly TimeSpan MaxDebt = TimeSpan.FromSeconds(2);

    [ViewVariables]
    private TimeSpan _debt;

    /// <summary>
    /// The real time that <see cref="_debt"/> is from.
    /// </summary>
    [ViewVariables]
    private TimeSpan _updated;

    /// <param name="now">The real time.</param>
    /// <param name="share">The part of the time that scripts may take in the long run.</param>
    public TimeSpan Get(TimeSpan now, float share)
    {
        var paid = (now - _updated) * share;
        return paid < _debt ? _debt - paid : TimeSpan.Zero;
    }

    /// <summary>
    /// When the debt is made up for, or was. Of several without any, it tells which has been without for the longest.
    /// </summary>
    /// <inheritdoc cref="Get"/>
    public TimeSpan GetPaidTime(float share)
    {
        return share > 0f ? _updated + _debt / share : TimeSpan.MaxValue;
    }

    /// <inheritdoc cref="Get"/>
    /// <param name="taken">What scripts took just now.</param>
    public void Add(TimeSpan taken, TimeSpan now, float share)
    {
        _debt = Get(now, share) + taken;
        if (_debt > MaxDebt)
            _debt = MaxDebt;

        _updated = now;
    }
}
