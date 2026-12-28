using System.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Object;
using Jint.Runtime;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Ends the script when it asks a built-in function for too large a result. It is known from what the function is given.
/// </summary>
public sealed class BuiltInArgumentChecks
{
    /// <summary>
    /// A limit of its own, as normalizing isn't priced by length alone.
    /// </summary>
    private const int MaxNormalizedLength = 10_000;

    /// <summary>
    /// How many functions can be bound, each from the one before it.
    /// </summary>
    private const int MaxBinds = 16;

    /// <summary>
    /// How many arguments those can have together.
    /// </summary>
    private const int MaxBoundArguments = 1000;

    /// <summary>
    /// Every function that takes a list of languages first.
    /// </summary>
    private const string LocaleFunctions = @"(() => {
        const constructors = Object.getOwnPropertyNames(Intl).map(name => Intl[name]).filter(value => typeof value == 'function');
        const methods = [String, Number, Date, Array, Object.getPrototypeOf(Uint8Array)].flatMap(constructor =>
            Object.getOwnPropertyNames(constructor.prototype).filter(name => name.startsWith('toLocale')).map(name => constructor.prototype[name]));
        return [...new Set([...constructors, ...constructors.map(value => value.supportedLocalesOf).filter(value => value), ...methods])];
    })()";

    private readonly long _limit;
    private readonly ScriptEngine _scripts;

    private BuiltInArgumentChecks(ScriptEngine scripts)
    {
        _limit = scripts.Limits.Memory;
        _scripts = scripts;
    }

    public static void AddTo(Dictionary<Function, Action<JsValue, JsValue[]>> checks, ScriptEngine scripts)
    {
        var engine = scripts.Jint;
        var instance = new BuiltInArgumentChecks(scripts);

        void Add(Action<JsValue, JsValue[]> check, params string[] functions)
        {
            foreach (var function in functions)
            {
                checks.Add((Function)engine.Evaluate(function), check);
            }
        }

        foreach (var function in engine.Evaluate(LocaleFunctions).AsArray())
        {
            checks[(Function)function] = instance.CheckLocales;
        }

        Add(instance.CheckJoin, "Array.prototype.join", "Object.getPrototypeOf(Uint8Array).prototype.join");
        Add(instance.CheckCopy, "Array.prototype.flat", "Array.prototype.concat",
            "String.prototype.concat", "String.raw", "Intl.ListFormat.prototype.format", "Intl.ListFormat.prototype.formatToParts");
        checks[(Function)engine.Evaluate("Array.prototype.toLocaleString")] = (thisObject, arguments) =>
        {
            instance.CheckCopy(thisObject, arguments);
            instance.CheckLocales(thisObject, arguments);
        };
        Add(instance.CheckStringify, "JSON.stringify");
        Add((_, arguments) => instance.CheckLocales(JsValue.Undefined, arguments[Math.Min(1, arguments.Length)..]), "String.prototype.localeCompare");
        Add((thisObject, arguments) => BoundedReplacement.Bound(scripts, thisObject, arguments),
            "String.prototype.replace", "String.prototype.replaceAll");
        Add((_, arguments) => BoundedReplacement.Bound(scripts, arguments.FirstOrDefault() ?? JsValue.Undefined, arguments),
            "RegExp.prototype[Symbol.replace]");
        Add(ToNumbers, "Intl.NumberFormat.prototype.formatToParts", "Intl.NumberFormat.prototype.formatRange",
            "Intl.NumberFormat.prototype.formatRangeToParts");
        Add(instance.CheckBind, "Function.prototype.bind");
        Add(instance.CheckDescriptors, "Object.create", "Object.defineProperties");
        Add(CheckNormalize, "String.prototype.normalize");
        Add(instance.CheckBuffer, "ArrayBuffer", "SharedArrayBuffer", "ArrayBuffer.prototype.resize", "ArrayBuffer.prototype.transfer",
            "ArrayBuffer.prototype.transferToFixedLength", "SharedArrayBuffer.prototype.grow");
        Add(instance.CheckTypedArray, "Int8Array", "Uint8Array", "Uint8ClampedArray", "Int16Array", "Uint16Array", "Int32Array",
            "Uint32Array", "Float16Array", "Float32Array", "Float64Array");
    }

    private void Check(double size)
    {
        if (size > _limit)
            throw new MemoryLimitExceededException($"The script asked for a result larger than its {_limit} bytes of memory");
    }

    private ValueMeter.Measured Measure(params JsValue[] values)
    {
        return ValueMeter.Measure(values, _limit);
    }

    private void CheckJoin(JsValue thisObject, JsValue[] arguments)
    {
        var separator = Measure(arguments).Size;
        var length = thisObject is ObjectInstance instance ? ValueMeter.GetLength(instance) : 1;
        Check(Measure(thisObject).Size + separator * length);
    }

    private void CheckCopy(JsValue thisObject, JsValue[] arguments)
    {
        Check(Measure(thisObject).Size + Measure(arguments).Size);
    }

    /// <summary>
    /// Every place in a list of languages counts, there or not.
    /// </summary>
    private void CheckLocales(JsValue thisObject, JsValue[] arguments)
    {
        if (arguments.At(0) is ObjectInstance locales)
            Check(ValueMeter.GetLength(locales));
    }

    private void CheckStringify(JsValue thisObject, JsValue[] arguments)
    {
        var (size, depth) = Measure(arguments.At(0));
        var indentation = arguments.At(2) switch
        {
            var space when space.IsUndefined() || space.IsNull() => 0,
            JsNumber number => Math.Clamp(number.AsNumber(), 0, 10),
            JsString text => Math.Min(text.Length, 10),
            _ => 10,
        };

        Check(size + size * indentation * depth);
    }

    /// <summary>
    /// Bounds how often a function can be bound, and to how many arguments.
    /// </summary>
    private void CheckBind(JsValue thisObject, JsValue[] arguments)
    {
        var binds = 1;
        var boundArguments = Math.Max(arguments.Length - 1, 0);
        for (var bound = thisObject as BindFunction; bound != null; bound = bound.BoundTargetFunction as BindFunction)
        {
            binds++;
            boundArguments += bound.BoundArguments.Length;
        }

        if (binds > MaxBinds || boundArguments > MaxBoundArguments)
        {
            throw _scripts.CreateRangeError(
                $"A function can only be bound {MaxBinds} times, and to {MaxBoundArguments} arguments in total");
        }
    }

    /// <summary>
    /// Several properties of each value in the second argument are looked up.
    /// </summary>
    private void CheckDescriptors(JsValue thisObject, JsValue[] arguments)
    {
        if (arguments.At(1) is ObjectInstance descriptors
            && descriptors.GetOwnProperties().Any(property => !property.Value.IsAccessorDescriptor() && PrototypeDepth.IsTooDeep(property.Value.Value)))
            throw _scripts.CreateRangeError(PrototypeDepth.Message);
    }

    private static void CheckNormalize(JsValue thisObject, JsValue[] arguments)
    {
        if (thisObject is ObjectInstance || TypeConverter.ToString(thisObject).Length > MaxNormalizedLength)
            throw new MemoryLimitExceededException($"Only a string of up to {MaxNormalizedLength} characters can be normalized");
    }

    private void CheckBuffer(JsValue thisObject, JsValue[] arguments)
    {
        if (arguments.Length > 0)
            Check(ToNumber(arguments));

        if (arguments.At(1) is ObjectInstance options && options.Get("maxByteLength") is var maximum && !maximum.IsUndefined())
            throw new MemoryLimitExceededException("Buffers that can grow aren't supported");
    }

    private void CheckTypedArray(JsValue thisObject, JsValue[] arguments)
    {
        if (arguments.Length == 0)
            return;

        // The size of a buffer was checked when it was made.
        if (arguments[0] is not ObjectInstance list)
            Check(ToNumber(arguments));
        else if (list is not JsArrayBuffer)
            Check(ValueMeter.GetLength(list));
    }

    /// <summary>
    /// For what writes out numbers for a language. It would take a long text of digits for a BigInt.
    /// </summary>
    public static void ToNumbers(JsValue thisObject, JsValue[] arguments)
    {
        for (var i = 0; i < arguments.Length; i++)
        {
            arguments[i] = JsNumber.Create(TypeConverter.ToNumber(arguments[i]));
        }
    }

    /// <summary>
    /// The script can give an object that decides on the number when asked. It is only asked once.
    /// </summary>
    private static double ToNumber(JsValue[] arguments)
    {
        var number = TypeConverter.ToNumber(arguments[0]);
        arguments[0] = JsNumber.Create(number);
        return number;
    }
}
