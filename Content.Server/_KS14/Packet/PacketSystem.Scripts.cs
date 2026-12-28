using System.Runtime.CompilerServices;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Scripting;
using Jint.Runtime;

namespace Content.Server._KS14.Packet;

/// <summary>
/// Runs scripts, all while the game thread waits for a <see cref="ScriptThread"/>: engines aren't thread-safe, and
/// scripts change components.
/// </summary>
public sealed partial class PacketSystem
{
    private readonly ScriptClock _scriptClock = new();

    /// <summary>
    /// The time that the scripts of all executors together took.
    /// </summary>
    private readonly ScriptTimeDebt _scriptTimeDebt = new();

    private float _scriptTimeShare;

    /// <summary>
    /// What is running right now. More than one, when a script's signal makes another one run.
    /// </summary>
    private readonly Stack<ScriptRun> _runningScripts = new();

    /// <summary>
    /// Runs a script until it is done or waits. A script that fails logs it and doesn't throw: a signal's sender still
    /// has other sinks to signal.
    /// </summary>
    /// <param name="byPlayer">Whether a player ran it, which lets the executor's timed out scripts go on, too.</param>
    private void RunScript(Entity<PacketExecutorComponent> executor, ScriptEngine engine, Action<ScriptEngine> script, bool byPlayer)
    {
        // What a script makes others run is still part of it.
        var endTime = _runningScripts.TryPeek(out var outerRun)
            ? outerRun.EndTime
            : _gameTiming.RealTime + executor.Comp.ScriptTimeout;

        if (byPlayer)
        {
            foreach (var run in engine.Runs)
            {
                if (run.Parked)
                    run.EndTime = endTime;

                run.Parked = false;
            }
        }

        RunStep(executor, engine.AddRun(endTime), () => script(engine));
    }

    /// <summary>
    /// Does a part of a run, up to where it ends or waits, and logs its errors.
    /// </summary>
    private void RunStep(Entity<PacketExecutorComponent> executor, ScriptRun run, Action step)
    {
        var engine = run.Engine;
        List<Exception> errors = [];
        _runningScripts.Push(run);
        try
        {
            // Each script that a signal of another one runs takes some of the game thread's stack, too.
            RuntimeHelpers.EnsureSufficientExecutionStack();
            AddScriptTime(executor, _scriptClock.Time(executor.Comp.StepTimeLimit,
                () => engine.Thread.Run(() => { errors = engine.RunStep(run, step); })));
        }
        catch (InsufficientExecutionStackException exception)
        {
            errors.Add(exception);
        }
        finally
        {
            _runningScripts.Pop();
        }

        if (run.Waits.Count == 0)
            engine.Runs.Remove(run);

        foreach (var error in errors)
        {
            LogScriptError(executor, engine, error);
        }

        if (engine.IsMemoryUsedUp && engine.Current == null && _executorEntities.GetValueOrDefault(executor) == engine)
        {
            AddLog(executor, Loc.GetString("executor-log-memory-used-up"));
            RemoveEngine(executor);
        }
    }

    /// <summary>
    /// Every executor pays for what its own scripts did, not for those of others that they made run.
    /// </summary>
    private void AddScriptTime(PacketExecutorComponent executorComponent, TimeSpan time)
    {
        var now = _gameTiming.RealTime;
        executorComponent.ScriptTimeDebt.Add(time, now, executorComponent.ScriptTimeShare);
        _scriptTimeDebt.Add(time, now, _scriptTimeShare);
        _scriptTimeThisTick += time;
    }

    /// <summary>
    /// Whether the executor's scripts, or all executors' together, have lately taken more than their share of the server's
    /// time. Until that has passed, only a player's program is run right away. One that owes nothing itself has to wait for the
    /// others only when they owe twice as much, so it comes before those that do.
    /// </summary>
    private bool IsBusy(PacketExecutorComponent executorComponent)
    {
        var now = _gameTiming.RealTime;
        var ownDebt = executorComponent.ScriptTimeDebt.Get(now, executorComponent.ScriptTimeShare);
        var sharedDebt = _scriptTimeDebt.Get(now, _scriptTimeShare);
        var maxSharedDebt = executorComponent.StepTimeLimit * (ownDebt > TimeSpan.Zero ? 1 : 2);
        return ownDebt > executorComponent.StepTimeLimit || sharedDebt > maxSharedDebt;
    }

    private void LogScriptError(Entity<PacketExecutorComponent> executor, ScriptEngine engine, Exception exception)
    {
        AddLog(executor, exception switch
        {
            ScriptLimitException { Limit: ScriptLimit.StepTime } => Loc.GetString("executor-log-step-too-long"),
            ScriptLimitException { Limit: ScriptLimit.GivenSize } => Loc.GetString("executor-log-value-too-large",
                ("size", engine.Limits.GivenSize)),
            ScriptLimitException { Limit: ScriptLimit.BigInt } => Loc.GetString("executor-log-no-bigint"),
            ScriptLimitException { Limit: ScriptLimit.ArrayRests } => Loc.GetString("executor-log-too-many-rests"),
            PromiseRejectedException rejected when engine.IsPending(rejected) => Loc.GetString("executor-log-not-awaited"),
            _ => exception.Message,
        });
    }

    /// <summary>
    /// Adds a line to what the executor shows at the end of the tick, as long as there is room.
    /// </summary>
    /// <param name="once">For a line that says nothing new when it is there already.</param>
    public void AddLog(PacketExecutorComponent executorComponent, string line, bool once = false)
    {
        var log = executorComponent.Log;
        if (log.Length >= executorComponent.MaxLogLength || once && log.Contains(line))
            return;

        if (log.Length + line.Length >= executorComponent.MaxLogLength)
        {
            line = line[..(executorComponent.MaxLogLength - log.Length)] + '\n' + Loc.GetString("executor-log-cut-off");
        }

        executorComponent.Log += line + '\n';
    }
}
