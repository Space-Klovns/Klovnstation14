using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._KS14.Packet;

/// <summary>
/// This handles execution of external system methods outside async functions.
/// </summary>
public sealed partial class PacketSystem
{
    /// <summary>
    /// Methods that are about to be called next tick.
    /// Filled from the thread pool, where scripts continue after waiting for something.
    /// </summary>
    private readonly ConcurrentQueue<Action> _callQueue = new();

    /// <summary>
    /// Invoke all system calls in call queue. One that throws doesn't keep the others from running.
    /// </summary>
    private void UpdateSystemCalls()
    {
        while (_callQueue.TryDequeue(out var action))
        {
            try
            {
                action.Invoke();
            }
            catch (Exception e)
            {
                // A warning, because a player's script can cause it with a wrong argument.
                Log.Warning($"A packet script's queued call failed: {e}");
            }
        }
    }

    public void TryWrapSystemCall(Action action)
    {
        if (Environment.CurrentManagedThreadId == _mainThreadId)
        {
            action.Invoke();
            return;
        }

        WrapSystemCall(action);
    }

    public async Task TryWrapSystemCallAsync(Action action)
    {
        if (Environment.CurrentManagedThreadId == _mainThreadId)
        {
            action.Invoke();
            return;
        }

        await WrapSystemCallAsync(action);
    }

    public void WrapSystemCall(Action action)
    {
        _callQueue.Enqueue(action);

        Thread.Sleep(1000 / _gameTiming.TickRate);
    }

    public async Task WrapSystemCallAsync(Action action)
    {
        _callQueue.Enqueue(action);

        await Task.Delay(1000 / _gameTiming.TickRate);
    }
}
