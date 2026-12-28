using Jint.Native.Promise;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// One run of a script: a program, a button's method or a signal's function, with all the async functions it called.
/// It owns what bounds it, so that other runs neither use it up nor renew it.
/// <para/>
/// An await on a promise that another run made goes on in a step of that run, and counts for it. JavaScript has no notion of
/// whose a promise is.
/// </summary>
public sealed class ScriptRun(ScriptEngine engine, ScriptRun.StatementCount statements, TimeSpan endTime)
{
    public readonly ScriptEngine Engine = engine;

    /// <summary>
    /// Shared by a run and those it made its own engine start.
    /// </summary>
    public readonly StatementCount Statements = statements;

    /// <summary>
    /// When it stops being continued, if it still waits for something then.
    /// </summary>
    public TimeSpan EndTime = endTime;

    /// <summary>
    /// Whether it waited past <see cref="EndTime"/>. It stays where it is until a player runs something.
    /// </summary>
    public bool Parked;

    /// <summary>
    /// What it waits for. With nothing here, it is done.
    /// </summary>
    public readonly List<ScriptWait> Waits = new();

    public sealed class StatementCount(int left)
    {
        public int Left = left;
    }
}

/// <summary>
/// A promise that a script waits for, and what to ask whether the wait is over.
/// </summary>
public sealed record ScriptWait(ManualPromise Promise, TryEndWait TryEnd);

/// <param name="result">What the promise gives to the script.</param>
public delegate bool TryEndWait(out object? result);
