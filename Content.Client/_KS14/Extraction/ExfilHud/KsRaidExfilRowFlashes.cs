using System.Numerics;
using Content.Shared._KS14.Extraction.ExfilHud;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     Which exits on the exfil panel flash, and how strongly: one whose status changed since the panel last had the
///         rows flashes a few times, one way if the player can use it now and another if they can't. An exit just found
///         doesn't, as nothing happened to it. Time is the UI's own clock. No controls here, so the rules can be tested
///         without a screen.
/// </summary>
public sealed class KsRaidExfilRowFlashes
{
    public static readonly TimeSpan FlashTime = TimeSpan.FromSeconds(2.4);

    private const int Pulses = 3;

    // By where the exit is, which is what stays the same about it: its number is its place in the list.
    private readonly Dictionary<Vector2, KsRaidExfilStatus> _states = new();
    private readonly Dictionary<Vector2, TimeSpan> _flashStarts = new();
    private EntityUid? _mapUid;

    /// <summary>
    ///     Notes the rows as they now are, and starts the flash of those that changed. Another map's rows start afresh.
    /// </summary>
    public void Update(TimeSpan now, EntityUid mapUid, IReadOnlyList<KsRaidExfilRow> rows)
    {
        if (mapUid != _mapUid)
        {
            Clear();
            _mapUid = mapUid;
        }

        foreach (var row in rows)
        {
            if (row.Position is not { } position)
                continue;

            if (_states.TryGetValue(position, out var previous) && previous != row.State)
                _flashStarts[position] = now;

            _states[position] = row.State;
        }
    }

    public void Clear()
    {
        _mapUid = null;
        _states.Clear();
        _flashStarts.Clear();
    }

    /// <summary>
    ///     How strongly the exit's row flashes now, from 0 to 1.
    /// </summary>
    public float GetStrength(TimeSpan now, Vector2 position)
    {
        return _flashStarts.TryGetValue(position, out var start) ? GetStrength(now - start) : 0f;
    }

    /// <summary>
    ///     How strong a flash is this long after it began, from 0 to 1.
    /// </summary>
    public static float GetStrength(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= FlashTime)
            return 0f;

        var wave = MathF.Sin((float)(elapsed / FlashTime) * MathF.PI * Pulses);
        return wave * wave;
    }
}
