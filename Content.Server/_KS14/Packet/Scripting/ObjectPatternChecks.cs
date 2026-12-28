using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// The functions for a check between the parts of an object pattern, as in '{ [key()]: {} = value(), ...rest }'. The key is a
/// symbol that scripts can't get hold of.
/// </summary>
public sealed class ObjectPatternChecks
{
    /// <summary>
    /// Checks the limits.
    /// </summary>
    public readonly ClrFunction GetKey;

    /// <summary>
    /// Checks the limits, and has the value that is taken apart checked before '...rest' copies its properties. For that, every
    /// object inherits a property with the key until the pattern has read it, which it does next.
    /// </summary>
    public readonly ClrFunction GetRestKey;

    /// <summary>
    /// Gives what the pattern takes, as it finds nothing by the key. Refuses a value that wasn't checked, as it doesn't
    /// inherit the property.
    /// </summary>
    public readonly ClrFunction GetRestValue;

    /// <param name="checkValue">Ends the script if the value is too large.</param>
    public ObjectPatternChecks(ScriptEngine engine, Action<JsValue> checkValue)
    {
        var jint = engine.Jint;
        ObjectInstance everyObject = jint.Intrinsics.Object.PrototypeObject;
        var key = jint.Evaluate("Symbol()");
        var isChecked = false;
        var getter = new ClrFunction(jint, string.Empty, (value, _) =>
        {
            everyObject.RemoveOwnProperty(key);
            checkValue(value);
            isChecked = true;
            return JsValue.Undefined;
        });
        var property = new GetSetPropertyDescriptor(getter, JsValue.Undefined, enumerable: false, configurable: true);

        GetKey = new ClrFunction(jint, string.Empty, (_, _) =>
        {
            engine.CheckLimits();
            return key;
        });
        GetRestKey = new ClrFunction(jint, string.Empty, (_, _) =>
        {
            engine.CheckLimits();
            isChecked = false;
            everyObject.FastSetProperty(key, property);
            return key;
        });
        GetRestValue = new ClrFunction(jint, string.Empty, (_, _) =>
        {
            everyObject.RemoveOwnProperty(key);
            return isChecked
                ? JsBoolean.True
                : throw new JavaScriptException(jint.Intrinsics.TypeError,
                    "'...' in a pattern only takes values that inherit from Object.prototype. A copy made with { ...value } does");
        });
    }
}
