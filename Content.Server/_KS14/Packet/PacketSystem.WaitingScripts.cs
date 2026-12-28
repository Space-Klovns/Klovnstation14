using System.Linq;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Scripting;
using Jint;
using Jint.Native;
using Jint.Native.Promise;

namespace Content.Server._KS14.Packet;

/// <summary>
/// Continues scripts that waited for something (sleep, call_async, data_receive). Jint's own ExecuteAsync continues them
/// on the thread pool.
/// </summary>
public sealed partial class PacketSystem
{
    /// <summary>
    /// The runs that the last tick had no time for. They come before others of the same executor, so that none waits for
    /// good.
    /// </summary>
    private readonly List<(Entity<PacketExecutorComponent> Executor, ScriptRun Run)> _leftOverRuns = new();

    /// <summary>
    /// What scripts took since this tick began to continue waiting ones. Those that signals and buttons ran before don't count,
    /// or they could leave no time for waiting ones.
    /// </summary>
    private TimeSpan _scriptTimeThisTick;

    private TimeSpan _scriptTickBudget;

    /// <summary>
    /// A promise for the script that is calling one of the executor's methods. It goes on with it in the first tick
    /// that the wait is over in.
    /// </summary>
    public JsValue WaitFor(Entity<PacketExecutorComponent> executor, TryEndWait tryEnd)
    {
        if (!_executorEntities.TryGetValue(executor, out var engine) || engine.Current is not { } run)
            throw new InvalidOperationException(Loc.GetString("executor-log-cannot-wait"));

        if (engine.Runs.Sum(other => other.Waits.Count) >= executor.Comp.MaxWaits && !DropParkedRun(engine))
            throw new InvalidOperationException(Loc.GetString("executor-log-too-many-waits", ("limit", executor.Comp.MaxWaits)));

        ManualPromise promise = default!;
        engine.Thread.Run(() => { promise = engine.Jint.Advanced.RegisterPromise(); });
        run.Waits.Add(new ScriptWait(promise, tryEnd));
        return promise.Promise;
    }

    /// <summary>
    /// A promise that has already failed, for the script that is calling one of the executor's methods.
    /// </summary>
    public JsValue Refuse(Entity<PacketExecutorComponent> executor, Exception reason)
    {
        if (!_executorEntities.TryGetValue(executor, out var engine))
            throw reason;

        var promise = JsValue.Undefined;
        engine.Thread.Run(() => { promise = engine.CreateRejection(reason.Message); });
        return promise;
    }

    /// <summary>
    /// Ends the oldest run that timed out, as nothing may ever let it go on.
    /// </summary>
    private static bool DropParkedRun(ScriptEngine engine)
    {
        if (engine.Runs.FirstOrDefault(run => run.Parked) is not { } parked)
            return false;

        parked.Waits.Clear();
        engine.Runs.Remove(parked);
        return true;
    }

    /// <summary>
    /// Whether a wait that began in this tick is over: calls take one tick.
    /// </summary>
    public TryEndWait UntilNextTick()
    {
        var start = _gameTiming.CurTick;
        return (out object? result) =>
        {
            result = null;
            return _gameTiming.CurTick > start;
        };
    }

    /// <param name="milliseconds">Until the next tick at least.</param>
    public TryEndWait UntilAfter(int milliseconds)
    {
        var end = _gameTiming.RealTime + TimeSpan.FromMilliseconds(milliseconds);
        return (out object? result) =>
        {
            result = null;
            return _gameTiming.RealTime >= end;
        };
    }

    private void UpdateWaitingScripts()
    {
        _scriptTimeThisTick = TimeSpan.Zero;

        // A copy, since a script can make this or another executor run something.
        var runs = _leftOverRuns
            .Union(_executorEntities.SelectMany(executor => executor.Value.Runs.Select(run => (executor.Key, run))))
            .OrderBy(run => run.Item1.Comp.ScriptTimeDebt.GetPaidTime(run.Item1.Comp.ScriptTimeShare))
            .ToArray();
        _leftOverRuns.Clear();
        foreach (var (executor, run) in runs)
        {
            if (_scriptTimeThisTick < _scriptTickBudget)
                ContinueRun(executor, run);
            else
                _leftOverRuns.Add((executor, run));
        }
    }

    private void ContinueRun(Entity<PacketExecutorComponent> executor, ScriptRun run)
    {
        if (run.Parked || run.Waits.Count == 0)
            return;

        if (_gameTiming.RealTime >= run.EndTime)
        {
            run.Parked = true;
            AddLog(executor, Loc.GetString("executor-log-timeout", ("seconds", executor.Comp.ScriptTimeout.TotalSeconds)), once: true);
            return;
        }

        foreach (var wait in run.Waits.ToArray())
        {
            // The ones that have to wait for their time still take no data.
            if (IsBusy(executor) || _scriptTimeThisTick >= _scriptTickBudget)
                return;

            // One before it can have killed the script.
            if (!run.Waits.Contains(wait) || !wait.TryEnd(out var result))
                continue;

            run.Waits.Remove(wait);
            RunStep(executor, run, () => wait.Promise.Resolve(run.Engine.CreateValue(result)));
        }
    }
}
