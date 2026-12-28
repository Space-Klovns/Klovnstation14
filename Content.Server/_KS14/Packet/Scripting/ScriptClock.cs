using System.Diagnostics;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Bounds how long the game waits for a step of a script. A step made by another one, such as by its signal, gets half of what
/// that has left, so it can't use up the time of the script that started it.
/// </summary>
public sealed class ScriptClock
{
    private long? _stepEnd;

    /// <summary>
    /// How long the steps made by the current one took.
    /// </summary>
    private TimeSpan _nestedTime;

    public bool IsStepOver => _stepEnd is { } end && Stopwatch.GetTimestamp() > end;

    /// <param name="stepTime">How long it may take, if no other step made this one.</param>
    /// <returns>How long it took by itself, without the steps it made.</returns>
    public TimeSpan Time(TimeSpan stepTime, Action step)
    {
        var start = Stopwatch.GetTimestamp();
        var outerEnd = _stepEnd;
        var outerNestedTime = _nestedTime;
        var ownTime = TimeSpan.Zero;
        _nestedTime = TimeSpan.Zero;
        _stepEnd = outerEnd is { } end
            ? start + Math.Max(0, end - start) / 2
            : start + (long)(stepTime.TotalSeconds * Stopwatch.Frequency);
        try
        {
            step();
        }
        finally
        {
            var time = Stopwatch.GetElapsedTime(start);
            ownTime = time - _nestedTime;
            _nestedTime = outerNestedTime + time;
            _stepEnd = outerEnd;
        }

        return ownTime;
    }
}
