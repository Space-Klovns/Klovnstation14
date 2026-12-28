using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Runs the scripts of one engine on a thread with a large stack, while the game thread waits. Recursion in a script is
/// stopped while most of that stack is still free, because an error takes stack for every level it leaves.
/// The two threads never run at once: what a script calls in the game runs on the game thread, and the script thread waits.
/// <para/>
/// The thread is there for one step of the engine and those it makes the same engine do, so what the thread allocates is
/// what the step allocates.
/// </summary>
public sealed class ScriptThread
{
    /// <summary>
    /// Only what is really used of it takes memory.
    /// </summary>
    private const int StackSize = 64 * 1024 * 1024;

    /// <summary>
    /// How much of the stack scripts may use. The rest is for errors.
    /// </summary>
    private const int UsableStack = StackSize / 32;

    /// <summary>
    /// The address down to which scripts may use this thread's stack. Zero on threads that aren't for scripts.
    /// </summary>
    [ThreadStatic]
    private static nint _usableStackEnd;

    private readonly Side _gameSide = new();
    private readonly Side _scriptSide = new();
    private Thread? _thread;

    /// <summary>
    /// Whether the script that runs on this thread has used all the stack it may.
    /// </summary>
    public static bool IsStackUsedUp => GetStackAddress() < _usableStackEnd;

    /// <summary>
    /// Does something with an engine on the script thread, and throws what it throws. Call it on the game thread.
    /// </summary>
    public void Run(Action action)
    {
        if (_thread != null)
        {
            Call(_gameSide, _scriptSide, action);
            return;
        }

        _thread = new Thread(ServeOnce, StackSize) { IsBackground = true, Name = "Packet script" };
        try
        {
            _thread.Start();
            Call(_gameSide, _scriptSide, action);
        }
        finally
        {
            _thread = null;
        }
    }

    /// <summary>
    /// A delegate of the same type, for scripts to call, that calls this one on the game thread.
    /// </summary>
    public Delegate OnGameThread(Delegate method)
    {
        var invoke = method.GetType().GetMethod(nameof(Action.Invoke))!;
        var types = invoke.GetParameters().Select(parameter => parameter.ParameterType).ToList();
        var name = nameof(WrapAction);
        if (invoke.ReturnType != typeof(void))
        {
            types.Add(invoke.ReturnType);
            name = nameof(WrapFunc);
        }

        // Jint looks at the parameters of the method behind the delegate, so it has to have the real ones.
        var wrapper = GetType()
            .GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(wrapper => wrapper.Name == name && wrapper.GetGenericArguments().Length == types.Count);
        return (Delegate)wrapper.MakeGenericMethod(types.ToArray()).Invoke(this, [method])!;
    }

    private Action<T> WrapAction<T>(Action<T> method) => arg => CallGame(() => method(arg));

    private Action<T1, T2> WrapAction<T1, T2>(Action<T1, T2> method) =>
        (arg1, arg2) => CallGame(() => method(arg1, arg2));

    private Action<T1, T2, T3> WrapAction<T1, T2, T3>(Action<T1, T2, T3> method) =>
        (arg1, arg2, arg3) => CallGame(() => method(arg1, arg2, arg3));

    private Func<TResult> WrapFunc<TResult>(Func<TResult> method) => () => CallGame(method);

    private Func<T, TResult> WrapFunc<T, TResult>(Func<T, TResult> method) => arg => CallGame(() => method(arg));

    private Func<T1, T2, TResult> WrapFunc<T1, T2, TResult>(Func<T1, T2, TResult> method) =>
        (arg1, arg2) => CallGame(() => method(arg1, arg2));

    private Func<T1, T2, T3, TResult> WrapFunc<T1, T2, T3, TResult>(Func<T1, T2, T3, TResult> method) =>
        (arg1, arg2, arg3) => CallGame(() => method(arg1, arg2, arg3));

    private TResult CallGame<TResult>(Func<TResult> function)
    {
        TResult result = default!;
        CallGame(() => { result = function(); });
        return result;
    }

    private void CallGame(Action action)
    {
        if (Thread.CurrentThread == _thread)
            Call(_scriptSide, _gameSide, action);
        else
            action();
    }

    private void ServeOnce()
    {
        _usableStackEnd = GetStackAddress() - UsableStack;
        _scriptSide.Serve(_gameSide);
    }

    /// <summary>
    /// Has the other side do something, and meanwhile does what the other side asks for.
    /// </summary>
    private static void Call(Side caller, Side called, Action action)
    {
        var request = new Request(action);
        called.Give(request);
        while (caller.Serve(called))
        {
        }

        request.Error?.Throw();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static nint GetStackAddress()
    {
        byte local = 0;
        return Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref local);
    }

    private sealed class Request(Action action)
    {
        public ExceptionDispatchInfo? Error;

        public void Execute()
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Error = ExceptionDispatchInfo.Capture(exception);
            }
        }
    }

    /// <summary>
    /// One of the two threads, and what the other one has given it to do.
    /// </summary>
    private sealed class Side
    {
        private readonly SemaphoreSlim _turn = new(0);
        private Request? _request;

        /// <param name="request">Null when what this side asked for is done.</param>
        public void Give(Request? request)
        {
            _request = request;
            _turn.Release();
        }

        /// <summary>
        /// Waits for this side's turn and does what it was given.
        /// </summary>
        /// <returns>False if what this side asked for is done instead.</returns>
        public bool Serve(Side other)
        {
            _turn.Wait();
            if (_request is not { } request)
                return false;

            request.Execute();
            other.Give(null);
            return true;
        }
    }
}
