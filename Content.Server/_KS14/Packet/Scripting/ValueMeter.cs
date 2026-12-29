using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Descriptors;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Tells how large the text or copy of a value would be, without making it. A value in many places counts in each of them,
/// but is only looked at once.
/// </summary>
public sealed class ValueMeter
{
    private readonly Dictionary<ObjectInstance, Measured> _measured = new(ReferenceEqualityComparer.Instance);
    private readonly long _limit;

    private ValueMeter(long limit)
    {
        _limit = limit;
    }

    /// <param name="Size">Characters of text, elements and properties.</param>
    /// <param name="Depth">How deeply objects are nested.</param>
    public readonly record struct Measured(long Size, int Depth);

    /// <param name="limit">There is no need to go on past this size.</param>
    public static Measured Measure(IEnumerable<JsValue> values, long limit)
    {
        var meter = new ValueMeter(limit);
        var total = new Measured();
        foreach (var value in values)
        {
            if (!meter.Add(ref total, value))
                break;
        }

        return total;
    }

    /// <summary>
    /// The length that Jint would take an object for a list of, the most there can be if a script decides it when asked.
    /// </summary>
    public static double GetLength(ObjectInstance instance)
    {
        if (instance is JsArray array)
            return array.Length;

        for (var owner = instance; owner != null; owner = owner.Prototype)
        {
            var property = owner.GetOwnProperty("length");
            if (property == PropertyDescriptor.Undefined)
                continue;

            if (property.IsAccessorDescriptor())
                return instance is JsTypedArray ? TypeConverter.ToNumber(instance.Get("length")) : double.PositiveInfinity;

            return property.Value is ObjectInstance ? double.PositiveInfinity : TypeConverter.ToNumber(property.Value);
        }

        return 0;
    }

    /// <returns>False once it is over the limit.</returns>
    private bool Add(ref Measured total, JsValue value)
    {
        var added = value switch
        {
            JsString text => new Measured(text.Length + 1L, 0),
            ObjectInstance instance => MeasureObject(instance),
            _ => new Measured(1, 0),
        };

        total = new Measured(total.Size + added.Size, Math.Max(total.Depth, added.Depth + 1));
        return total.Size <= _limit;
    }

    private Measured MeasureObject(ObjectInstance instance)
    {
        // What isn't a script's own list or record is either not looked into, or checks the limits by itself.
        if (_measured.TryGetValue(instance, out var measured) || instance is not (JsArray or JsObject))
            return measured with { Size = measured.Size + 1 };

        if (ScriptThread.IsStackUsedUp || PrototypeDepth.IsTooDeep(instance))
            return new Measured(_limit + 1, 0);

        _measured[instance] = new Measured(); // It can be inside itself.
        var total = new Measured(1, 0);
        if (instance is JsArray array)
            AddElements(ref total, array);
        else
            AddProperties(ref total, instance);

        _measured[instance] = total;
        return total;
    }

    private void AddElements(ref Measured total, JsArray array)
    {
        // Empty places count, too.
        if (array.Length > _limit)
        {
            total = new Measured(array.Length, 1);
            return;
        }

        for (var i = 0; i < array.Length; i++)
        {
            var property = array.GetOwnProperty(i);
            var element = property.IsAccessorDescriptor() ? JsValue.Undefined : property.Value ?? JsValue.Undefined;
            if (!Add(ref total, element))
                return;
        }
    }

    private void AddProperties(ref Measured total, ObjectInstance instance)
    {
        foreach (var (key, property) in instance.GetOwnProperties())
        {
            if (!Add(ref total, key) || !property.IsAccessorDescriptor() && !Add(ref total, property.Value))
                return;
        }
    }
}
