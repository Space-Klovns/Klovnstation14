using System.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// An object of the game as scripts see it. Jint's own wrapper does the work, after the limits were checked.
/// </summary>
public sealed class GuardedClrObject : ObjectInstance, IObjectWrapper
{
    public object Target { get; }

    private readonly ScriptEngine _scripts;
    private readonly ObjectInstance _wrapper;

    public GuardedClrObject(ScriptEngine engine, ObjectInstance wrapper, object target) : base(engine.Jint)
    {
        Target = target;
        _scripts = engine;
        _wrapper = wrapper;
        Prototype = wrapper.Prototype;
    }

    public override JsValue Get(JsValue property, JsValue receiver)
    {
        _scripts.CheckLimits();
        var value = _wrapper.Get(property, _wrapper);
        return value is Function function ? Guard(function, property) : value;
    }

    public override bool Set(JsValue property, JsValue value, JsValue receiver)
    {
        _scripts.CheckLimits();
        _scripts.CheckGiven(this, [value]);
        return _wrapper.Set(property, value, _wrapper);
    }

    private ClrFunction Guard(Function function, JsValue property)
    {
        return new ClrFunction(Engine,
            property is JsString ? property.ToString() : string.Empty,
            (thisObject, arguments) =>
            {
                _scripts.CheckLimits();
                _scripts.CheckGiven(thisObject, arguments);
                return BuiltInFunctionGuard.CallFunction(function, thisObject is GuardedClrObject guarded ? guarded._wrapper : thisObject, arguments);
            });
    }

    public override bool HasProperty(JsValue property)
    {
        return _wrapper.HasProperty(property);
    }

    public override PropertyDescriptor GetOwnProperty(JsValue property)
    {
        return Guard(property, _wrapper.GetOwnProperty(property));
    }

    /// <summary>
    /// Scripts can get hold of the functions in it.
    /// </summary>
    private PropertyDescriptor Guard(JsValue property, PropertyDescriptor descriptor)
    {
        if (descriptor == PropertyDescriptor.Undefined)
            return descriptor;

        return new GetSetPropertyDescriptor(
            new ClrFunction(Engine, "get", (_, _) => Get(property, this)),
            new ClrFunction(Engine, "set", (_, arguments) => Set(property, arguments.At(0), this) ? JsBoolean.True : JsBoolean.False),
            descriptor.Enumerable,
            descriptor.Configurable);
    }

    public override bool DefineOwnProperty(JsValue property, PropertyDescriptor desc)
    {
        return !_wrapper.HasProperty(property) && _wrapper.DefineOwnProperty(property, desc);
    }

    public override bool Delete(JsValue property)
    {
        return _wrapper.Delete(property);
    }

    public override List<JsValue> GetOwnPropertyKeys(Types types = Types.String | Types.Symbol)
    {
        return _wrapper.GetOwnPropertyKeys(types);
    }

    public override IEnumerable<KeyValuePair<JsValue, PropertyDescriptor>> GetOwnProperties()
    {
        return _wrapper.GetOwnProperties().Select(property => KeyValuePair.Create(property.Key, Guard(property.Key, property.Value)));
    }

    public override object ToObject()
    {
        return Target;
    }

    public override bool Equals(JsValue? other)
    {
        return other is GuardedClrObject guarded && Equals(guarded.Target, Target);
    }

    public override int GetHashCode()
    {
        return Target.GetHashCode();
    }
}
