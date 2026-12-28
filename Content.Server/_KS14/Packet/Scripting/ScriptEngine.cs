using System.Linq;
using Jint;
using Jint.Constraints;
using Jint.Native;
using Jint.Native.Error;
using Jint.Native.Function;
using Jint.Native.Promise;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// A Jint engine with the runs of its scripts and everything that bounds them. All limits are checked in
/// <see cref="CheckLimits"/>: before each statement and each call of a built-in function, and in Jint's own loops.
/// Only for its <see cref="Thread"/>, except where it says otherwise.
/// </summary>
public sealed class ScriptEngine : IDisposable
{
    public readonly Engine Jint;
    public readonly ScriptLimits Limits;

    /// <summary>
    /// Everything that may run a script's code is done on it.
    /// </summary>
    public readonly ScriptThread Thread;

    /// <summary>
    /// The runs that wait for something, the oldest first.
    /// </summary>
    public readonly List<ScriptRun> Runs = new();

    /// <summary>
    /// The run that this engine is doing a step of, the innermost if there are more. For any thread.
    /// </summary>
    public ScriptRun? Current { get; private set; }

    /// <summary>
    /// How many bytes all steps that ended allocated. For any thread.
    /// </summary>
    public long Allocated { get; private set; }

    /// <summary>
    /// Whether it has allocated all it may, and with that may hold too much. For any thread.
    /// </summary>
    public bool IsMemoryUsedUp => Allocated > Limits.EngineMemory;

    private static readonly TimeSpan PromiseTimeout = TimeSpan.FromTicks(1);

    /// <summary>
    /// Jint takes zero for no limit.
    /// </summary>
    private static readonly TimeSpan MinRegexTime = TimeSpan.FromMilliseconds(1);

    private readonly ScriptClock _clock;
    private readonly MemoryLimitConstraint _memoryConstraint;
    private readonly ErrorConstructor _error;
    private readonly ErrorConstructor _rangeError;
    private readonly ErrorConstructor _syntaxError;
    private readonly Dictionary<Function, Action<JsValue, JsValue[]>> _argumentChecks = new();
    private readonly List<(JsValue Promise, JsValue Reason)> _rejections = new();
    private readonly OperandChecks _operandChecks;
    private bool _guarded;

    /// <summary>
    /// What the thread had allocated when the current step began. The thread is for this engine alone.
    /// </summary>
    private long _allocatedBefore;

    /// <summary>
    /// How many steps are being done, each in the one before it.
    /// </summary>
    private int _steps;

    /// <summary>
    /// What the current step made without the thread allocating it, or before it does.
    /// </summary>
    private long _charged;

    /// <param name="thread">The one this is called on, for this engine alone.</param>
    /// <param name="clock">Shared by the engines whose scripts can make each other run.</param>
    /// <param name="setUp">Gives scripts their methods, types and constants.</param>
    public ScriptEngine(ScriptLimits limits, ScriptThread thread, ScriptClock clock, Action<ScriptEngine> setUp)
    {
        Limits = limits;
        Thread = thread;
        _clock = clock;
        Jint = new Engine(SetOptions);
        _memoryConstraint = Jint.Constraints.Find<MemoryLimitConstraint>()!;
        _error = (ErrorConstructor)Jint.GetValue("Error");
        _rangeError = (ErrorConstructor)Jint.GetValue("RangeError");
        _syntaxError = (ErrorConstructor)Jint.GetValue("SyntaxError");
        Jint.Advanced.PromiseRejectionTracker += OnPromiseRejection;

        setUp(this);
        BuiltInFunctionGuard.Apply(this, _argumentChecks);
        _operandChecks = new OperandChecks(this);
        _guarded = true;
    }

    private void SetOptions(Options options)
    {
        // Jint also checks it before it makes a long text. Our own constraint counts over the whole step.
        options.LimitMemory(Limits.Memory);
        UnsupportedFeatures.SetOptions(options);
        options.ExperimentalFeatures = ExperimentalFeature.TaskInterop;
        options.Constraint(new StatementConstraint(this));
        options.Constraint(new NativeLoopConstraint(this));

        // It comes later than CheckLimits, but also where Jint checks no constraints.
        options.Constraints.StackOverflowGuard = true;
        options.Constraints.RegexTimeout = Limits.RegexTime > MinRegexTime ? Limits.RegexTime : MinRegexTime;
        options.Constraints.MaxArraySize = (uint)Limits.Memory;

        // Scripts can't block the thread.
        options.AgentCanSuspend = false;

        // How long Jint blocks this thread for a promise given to a method that takes something else. No wait can end
        // meanwhile, as that needs this thread. Zero would be forever.
        options.Constraints.PromiseTimeout = PromiseTimeout;

        // What scripts give to objects of the game: written to them, and given to their methods and constructors.
        options.Interop.WrapObjectHandler = (engine, target, type) =>
            new GuardedClrObject(this, ObjectWrapper.Create(engine, target, type), target);
        options.Interop.CreateTypeReferenceObject = (_, _, arguments) =>
        {
            CheckGiven(JsValue.Undefined, arguments);
            return null;
        };
    }

    /// <summary>
    /// Adds a global function that calls the game.
    /// </summary>
    public void SetMethod(string name, Delegate method)
    {
        Jint.SetValue(name, method);
        _argumentChecks.Add((Function)Jint.GetValue(name), CheckGiven);
    }

    /// <summary>
    /// Ends the running script if it went over a limit.
    /// </summary>
    public void CheckLimits()
    {
        if (!_guarded)
            return;

        if (ScriptThread.IsStackUsedUp)
            throw CreateRangeError("Maximum call stack size exceeded");

        if (_clock.IsStepOver)
            throw new ScriptLimitException(ScriptLimit.StepTime);

        _memoryConstraint.Check();
        Reserve(0);
    }

    /// <summary>
    /// The error for something that a script can do in another way.
    /// </summary>
    public JavaScriptException CreateRangeError(string message)
    {
        return new JavaScriptException(_rangeError, message);
    }

    /// <summary>
    /// Ends the running script if it has less memory left than it is about to use.
    /// </summary>
    public void Reserve(long bytes)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread() - _allocatedBefore + _charged + bytes;
        if (Current != null && allocated > Limits.Memory)
            throw new MemoryLimitExceededException($"Script has allocated {allocated} but is limited to {Limits.Memory}");
    }

    /// <summary>
    /// As <see cref="Reserve"/>, for what the thread may not allocate itself, such as in buffers that are used again.
    /// </summary>
    public void Charge(long bytes)
    {
        _charged += bytes;
        Reserve(0);
    }

    /// <summary>
    /// Runs code of a script, in a step.
    /// </summary>
    public void Evaluate(string code)
    {
        try
        {
            var script = _operandChecks.AddTo(UnsupportedFeatures.Parse(code));

            // Reading the code takes memory by its length, which has a limit of its own.
            if (_steps == 1)
                StartCountingMemory();

            Jint.Evaluate(script);
        }
        catch (ScriptPreparationException exception)
        {
            throw new JavaScriptException(_syntaxError, exception.InnerException?.Message ?? exception.Message);
        }
    }

    /// <summary>
    /// Makes a value that the script waited for, at the start of a step. It isn't the script that allocates it.
    /// </summary>
    public JsValue CreateValue(object? data)
    {
        var value = ScriptData.Create(Jint, data);
        StartCountingMemory();
        return value;
    }

    /// <summary>
    /// A promise that failed with an error of this text.
    /// </summary>
    public JsValue CreateRejection(string message)
    {
        var promise = Jint.Advanced.RegisterPromise();
        promise.Reject(_error.Construct(message));
        return promise.Promise;
    }

    /// <summary>
    /// Ends the script if the game would get too large a value from it. Checked before the value is converted.
    /// </summary>
    public void CheckGiven(JsValue thisObject, JsValue[] arguments)
    {
        if (ValueMeter.Measure(arguments, Limits.GivenSize).Size > Limits.GivenSize)
            throw new ScriptLimitException(ScriptLimit.GivenSize);
    }

    /// <summary>
    /// Does a part of a run, up to where it ends or waits. An error only ends the async function it is in: the others
    /// that were ready to go on still do.
    /// </summary>
    /// <returns>The errors, for the log.</returns>
    public List<Exception> RunStep(ScriptRun run, Action step)
    {
        var errors = new List<Exception>();
        var outer = Current;
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        Current = run;
        _steps++;
        try
        {
            if (outer == null)
                StartCountingMemory();

            Try(errors, step);

            // An outer step of this engine does it otherwise.
            if (outer == null)
            {
                while (!Try(errors, Jint.Advanced.ProcessTasks))
                {
                }

                TakeRejections(errors);
            }
        }
        finally
        {
            Current = outer;
            _steps--;
            if (outer == null)
                Allocated += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        }

        return errors;
    }

    private void StartCountingMemory()
    {
        _allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        _charged = 0;
        _memoryConstraint.Reset();
    }

    private bool Try(List<Exception> errors, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (PromiseRejectedException exception) when (!IsPending(exception))
        {
            // The promise a method was given had already failed. It is logged with the rejections.
            if (_rejections.All(rejection => rejection.Reason != exception.RejectedValue))
                _rejections.Add((JsValue.Undefined, exception.RejectedValue));
        }
        catch (Exception exception)
        {
            // Past a limit, everything that is left to do fails the same way.
            if (exception is JavaScriptException || errors.All(error => error.GetType() != exception.GetType()))
                errors.Add(exception);
        }

        return false;
    }

    /// <summary>
    /// Whether a method was given a promise that isn't done yet. Jint reports it as rejected with this text, so this has to
    /// change with Jint's wording. A script that rejects one with the same text is taken for it.
    /// </summary>
    public bool IsPending(PromiseRejectedException exception)
    {
        return exception.RejectedValue is JsString text
               && text.ToString() == $"Timeout of {PromiseTimeout} reached";
    }

    private void OnPromiseRejection(object? sender, PromiseRejectionTrackerEventArgs args)
    {
        if (args.Operation == PromiseRejectionOperation.Reject)
            _rejections.Add((args.Promise, args.Value ?? JsValue.Undefined));
        else
            _rejections.RemoveAll(rejection => ReferenceEquals(rejection.Promise, args.Promise));
    }

    /// <summary>
    /// The errors of async functions that nothing waits for.
    /// </summary>
    private void TakeRejections(List<Exception> errors)
    {
        var rejections = _rejections.ToArray();
        _rejections.Clear();
        foreach (var (_, reason) in rejections)
        {
            // Its text can be made by the script.
            Try(errors, () => errors.Add(new Exception(new PromiseRejectedException(reason).Message)));
        }
    }

    /// <summary>
    /// A run of a script that starts now.
    /// </summary>
    /// <param name="endTime">Only for a run that no other one started.</param>
    public ScriptRun AddRun(TimeSpan endTime)
    {
        var statements = Current?.Statements ?? new ScriptRun.StatementCount(Limits.Statements);
        var run = new ScriptRun(this, statements, endTime);
        Runs.Add(run);
        return run;
    }

    public void Dispose()
    {
        Jint.Dispose();
    }

    private void CountStatement()
    {
        if (Current is { } run && --run.Statements.Left < 0)
            throw new StatementsCountOverflowException();
    }

    /// <summary>
    /// Checked for every statement and every function a script calls. Unlike Jint's own, it isn't reset for each of them.
    /// </summary>
    private sealed class StatementConstraint(ScriptEngine engine) : Constraint
    {
        public override void Check()
        {
            engine.CountStatement();
            engine.CheckLimits();
        }

        public override void Reset()
        {
        }
    }

    /// <summary>
    /// Jint only checks this kind between the iterations of its own functions.
    /// </summary>
    private sealed class NativeLoopConstraint(ScriptEngine engine) : Constraint
    {
        public override bool IsAmortizable => true;

        public override void Check()
        {
            engine.CheckLimits();
        }

        public override void Reset()
        {
        }
    }
}
