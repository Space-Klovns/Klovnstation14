using System.Net;
using System.Threading;

namespace Content.Server._KS14.Voice;

/// <summary>
///     Counts failed voice page authentications by address, and says which addresses have had too many. Safe to call
///         from any thread.
/// </summary>
public sealed class KsVoiceAuthThrottle
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>
    ///     Above this many tracked addresses, stale ones are swept out whenever a new failure is recorded.
    /// </summary>
    private const int MaxTrackedAddresses = 256;

    private readonly Dictionary<IPAddress, Queue<DateTime>> _failures = [];
    private readonly Lock _lock = new();
    private volatile int _failuresPerMinute;

    /// <summary>
    ///     How many failures within <see cref="Window"/> an address is refused at.
    /// </summary>
    public int FailuresPerMinute
    {
        get => _failuresPerMinute;
        set => _failuresPerMinute = value;
    }

    public void RecordFailure(IPAddress remoteAddress)
    {
        lock (_lock)
        {
            if (!_failures.TryGetValue(remoteAddress, out var failures))
                _failures[remoteAddress] = failures = new Queue<DateTime>();

            failures.Enqueue(DateTime.UtcNow);

            // Addresses that never come back are otherwise only pruned when they reconnect.
            if (_failures.Count > MaxTrackedAddresses)
                PruneNoLock();
        }
    }

    public bool IsThrottled(IPAddress remoteAddress)
    {
        lock (_lock)
        {
            if (!_failures.TryGetValue(remoteAddress, out var failures))
                return false;

            var cutoff = DateTime.UtcNow - Window;
            while (failures.TryPeek(out var time) && time < cutoff)
                failures.Dequeue();

            if (failures.Count == 0)
            {
                _failures.Remove(remoteAddress);
                return false;
            }

            return failures.Count >= _failuresPerMinute;
        }
    }

    private void PruneNoLock()
    {
        var cutoff = DateTime.UtcNow - Window;
        foreach (var (address, failures) in _failures)
        {
            while (failures.TryPeek(out var time) && time < cutoff)
                failures.Dequeue();

            if (failures.Count == 0)
                _failures.Remove(address);
        }
    }
}
