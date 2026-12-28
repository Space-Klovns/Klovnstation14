using System.Linq;
using System.Reflection;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Object;
using Jint.Native.Symbol;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Makes an engine's built-in functions check its limits when they are called.
/// </summary>
public sealed class BuiltInFunctionGuard
{
    /// <summary>
    /// Objects with built-in functions that no property of the global object leads to.
    /// </summary>
    private const string HiddenObjects = @"[
        function* () {}, async function* () {}, async function () {}, (function* () {})(), (async function* () {})(),
        [].values(), ''[Symbol.iterator](), new Map().entries(), new Set().values(), ''.matchAll(/a/g),
        [].values().map(value => value), Iterator.from({ next() {} }), Object.getPrototypeOf(Uint8Array),
        new Intl.Segmenter().segment(''), new Intl.Segmenter().segment('')[Symbol.iterator]()]";

    public static readonly Func<Function, JsValue, JsValue[], JsValue> CallFunction =
        typeof(Function).GetMethod("Call", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(JsValue), typeof(JsValue[])])!
            .CreateDelegate<Func<Function, JsValue, JsValue[], JsValue>>();

    private readonly ScriptEngine _engine;
    private readonly Dictionary<Function, Action<JsValue, JsValue[]>> _argumentChecks;
    private readonly Dictionary<Function, JsValue> _guarded = new();
    private readonly HashSet<ObjectInstance> _found = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<ObjectInstance> _unguarded = new();

    private BuiltInFunctionGuard(ScriptEngine engine, Dictionary<Function, Action<JsValue, JsValue[]>> argumentChecks)
    {
        _engine = engine;
        _argumentChecks = argumentChecks;
    }

    /// <summary>
    /// Guards every function that scripts can get hold of. The engine must not have run any of them yet.
    /// </summary>
    /// <param name="argumentChecks">For functions that need more than <see cref="ScriptEngine.CheckLimits"/>. Gets those of
    /// <see cref="BuiltInArgumentChecks"/>, too.</param>
    public static void Apply(ScriptEngine engine, Dictionary<Function, Action<JsValue, JsValue[]>> argumentChecks)
    {
        var jint = engine.Jint;
        UnsupportedFeatures.RemoveFrom(jint);
        BuiltInArgumentChecks.AddTo(argumentChecks, engine);
        var guard = new BuiltInFunctionGuard(engine, argumentChecks);
        guard.Find(jint.Global);
        guard.Find(jint.Evaluate(HiddenObjects));
        while (guard._unguarded.TryPop(out var instance))
        {
            guard.GuardProperties(instance);
        }
    }

    private void Find(JsValue? value)
    {
        if (value is ObjectInstance instance && _found.Add(instance))
            _unguarded.Push(instance);
    }

    private void GuardProperties(ObjectInstance instance)
    {
        // Error is TypeError's, for one.
        if (instance.Prototype is Constructor prototype)
            instance.Prototype = (ObjectInstance)Guard(prototype)!;

        Find(instance.Prototype);
        foreach (var (key, property) in instance.GetOwnProperties().ToArray())
        {
            var isAccessor = property.IsAccessorDescriptor();
            var value = isAccessor ? null : property.Value;
            Find(value);
            Find(property.Get);
            Find(property.Set);

            // The rest can't be replaced: Function.prototype, and its Symbol.hasInstance, which calls nothing.
            if (!property.Configurable)
                continue;

            if (isAccessor)
                instance.DefineOwnProperty(key, new GetSetPropertyDescriptor(Guard(property.Get), Guard(property.Set), property.Enumerable, property.Configurable));
            else if (Guard(value) is { } guarded && !ReferenceEquals(guarded, value))
                instance.DefineOwnProperty(key, new PropertyDescriptor(guarded, property.Writable, property.Enumerable, property.Configurable));
        }
    }

    private JsValue? Guard(JsValue? value)
    {
        // Eval and the constructors of functions only throw, see UnsupportedFeatures. Jint has to know Promise again, and types
        // of the game check the limits themselves.
        if (value is not Function function
            || function is EvalFunction or TypeReference
            || function is Constructor && function.Get("name").ToString() is var name && (name == "Promise" || name.EndsWith("Function")))
            return value;

        if (_guarded.TryGetValue(function, out var guarded))
            return guarded;

        guarded = function is Constructor constructor
            ? new GuardedConstructor(this, constructor)
            : new ClrFunction(_engine.Jint,
                function.Get("name").ToString(),
                (thisObject, arguments) => Call(function, thisObject, arguments),
                (int)function.Get("length").AsNumber(),
                PropertyFlag.Configurable);
        _guarded.Add(function, guarded);
        Find(guarded);
        return guarded;
    }

    private void Check(Function function, JsValue thisObject, JsValue[] arguments)
    {
        _engine.CheckLimits();
        if (PrototypeDepth.IsTooDeep(thisObject) || arguments.Any(PrototypeDepth.IsTooDeep))
            throw _engine.CreateRangeError(PrototypeDepth.Message);

        if (_argumentChecks.TryGetValue(function, out var check))
            check(thisObject, arguments);
    }

    /// <summary>
    /// Checks the limits and calls a function. An error is thrown anew after it was caught, which gives back the stack
    /// that it took to get here. Keeping its stack trace would take memory for each level at every level.
    /// </summary>
    private JsValue Call(Function function, JsValue thisObject, JsValue[] arguments)
    {
        Exception error;
        try
        {
            Check(function, thisObject, arguments);
            var result = CallFunction(function, thisObject, arguments);
            return result is ClrFunction made && GetTag(thisObject) is { } tag && tag.StartsWith("Intl.") ? GuardMade(made, tag) : result;
        }
        catch (Exception exception)
        {
            error = exception;
        }

        throw error;
    }

    /// <summary>
    /// Some functions of Intl's objects are only made when a script asks for them.
    /// </summary>
    private JsValue GuardMade(ClrFunction made, string tag)
    {
        if (_guarded.ContainsValue(made))
            return made;

        if (tag == "Intl.NumberFormat")
            _argumentChecks.TryAdd(made, BuiltInArgumentChecks.ToNumbers);

        return Guard(made)!;
    }

    private static string? GetTag(JsValue value)
    {
        return (value as ObjectInstance)?.Prototype?.Get(GlobalSymbolRegistry.ToStringTag).ToString();
    }

    private sealed class GuardedConstructor : Constructor
    {
        private readonly Constructor _constructor;
        private readonly BuiltInFunctionGuard _guard;

        public GuardedConstructor(BuiltInFunctionGuard guard, Constructor constructor)
            : base(guard._engine.Jint, constructor.Get("name").ToString())
        {
            _constructor = constructor;
            _guard = guard;
            Prototype = constructor.Prototype;
            foreach (var (key, property) in constructor.GetOwnProperties().ToArray())
            {
                DefineOwnProperty(key, new PropertyDescriptor(property));
            }
        }

        protected override JsValue Call(JsValue thisObject, JsValue[] arguments)
        {
            return _guard.Call(_constructor, thisObject, arguments);
        }

        public override ObjectInstance Construct(JsValue[] arguments, JsValue newTarget)
        {
            _guard.Check(_constructor, JsValue.Undefined, arguments);
            return _constructor.Construct(arguments, ReferenceEquals(newTarget, this) ? _constructor : newTarget);
        }
    }
}
