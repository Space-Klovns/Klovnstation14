namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     When the exfil panel is open. It starts folded, opens by itself for a few seconds on entering a raid, every few
///         minutes after, and whenever the rows change (a point found, one closing), and a click opens it until the
///         next click, or closes it at once if it was open. Time is the UI's own clock. No controls here, so the rules
///         can be tested without a screen.
/// </summary>
public sealed class KsRaidExfilHudFolding
{
    public static readonly TimeSpan EnterOpenTime = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan InfoOpenTime = TimeSpan.FromSeconds(7);
    public static readonly TimeSpan PeriodicOpenTime = TimeSpan.FromSeconds(6);
    public static readonly TimeSpan PeriodicInterval = TimeSpan.FromMinutes(3);

    private EntityUid? _mapUid;
    private int _revision;
    private bool _pinned;
    private TimeSpan _openUntil;
    private TimeSpan _nextPeriodic;

    /// <summary>
    ///     Notes where the local player is and what the server last told them: <paramref name="mapUid"/> is null when
    ///         they are not in a raid.
    /// </summary>
    public void Update(TimeSpan now, EntityUid? mapUid, int revision)
    {
        if (mapUid != _mapUid)
        {
            // Entering a raid, or leaving one, starts the panel afresh.
            _mapUid = mapUid;
            _revision = revision;
            _pinned = false;
            _openUntil = mapUid == null ? now : now + EnterOpenTime;
            _nextPeriodic = now + PeriodicInterval;
            return;
        }

        if (mapUid == null)
            return;

        if (revision != _revision)
        {
            _revision = revision;
            OpenFor(now, InfoOpenTime);
        }

        if (now >= _nextPeriodic)
        {
            _nextPeriodic = now + PeriodicInterval;
            OpenFor(now, PeriodicOpenTime);
        }
    }

    public bool IsOpen(TimeSpan now)
    {
        return _pinned || now < _openUntil;
    }

    /// <summary>
    ///     A click on the panel.
    /// </summary>
    public void Toggle(TimeSpan now)
    {
        if (IsOpen(now))
        {
            _pinned = false;
            _openUntil = now;
        }
        else
        {
            _pinned = true;
        }
    }

    private void OpenFor(TimeSpan now, TimeSpan time)
    {
        if (now + time > _openUntil)
            _openUntil = now + time;
    }
}
