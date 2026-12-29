using System.Linq;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Robust.Shared.Toolshed.TypeParsers;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Copies values out of an engine and into another one: text, numbers, booleans, and lists and records of those. A copy holds
/// nothing of the engine it came from.
/// </summary>
public static class ScriptData
{
    private const int MaxDepth = 64;

    /// <summary>
    /// Runs no code of the script.
    /// </summary>
    /// <param name="maxValues">How many values there can be, with everything inside.</param>
    /// <returns>False if there is something else in it, or too much.</returns>
    public static bool TryCopy(JsValue value, int maxValues, out object? copy)
    {
        return TryCopy(value, MaxDepth, ref maxValues, out copy);
    }

    private static bool TryCopy(JsValue? value, int depthLeft, ref int valuesLeft, out object? copy)
    {
        copy = null;
        if (depthLeft < 0 || --valuesLeft < 0)
            return false;

        switch (value)
        {
            case null or JsNull or JsUndefined:
                return true;
            case JsBoolean or JsNumber or JsString:
                copy = value.ToObject();
                return true;
            case JsArray array:
                return TryCopyList(array, depthLeft - 1, ref valuesLeft, out copy);
            case JsObject record:
                return TryCopyRecord(record, depthLeft - 1, ref valuesLeft, out copy);
            case GuardedClrObject { Target: IAsType<string> id }:
                copy = id.AsType();
                return true;
            case GuardedClrObject { Target: Array { Rank: 1 } list }:
                return TryCopyGameList(list, ref valuesLeft, out copy);
            default:
                return false;
        }
    }

    private static bool TryCopyList(JsArray array, int depthLeft, ref int valuesLeft, out object? copy)
    {
        copy = null;
        if (array.Length > valuesLeft)
            return false;

        var list = new object?[array.Length];
        copy = list;
        for (var i = 0; i < list.Length; i++)
        {
            var property = array.GetOwnProperty(i);
            if (property.IsAccessorDescriptor() || !TryCopy(property.Value, depthLeft, ref valuesLeft, out list[i]))
                return false;
        }

        return true;
    }

    private static bool TryCopyRecord(JsObject instance, int depthLeft, ref int valuesLeft, out object? copy)
    {
        var record = new Dictionary<string, object?>();
        copy = record;
        foreach (var (key, property) in instance.GetOwnProperties())
        {
            if (!property.Enumerable || key is not JsString)
                continue;

            if (property.IsAccessorDescriptor() || !TryCopy(property.Value, depthLeft, ref valuesLeft, out var value))
                return false;

            record.Add(key.ToString(), value);
        }

        return true;
    }

    /// <summary>
    /// A list from a device's state, such as its materials and how much there is of each. The ids of prototypes are
    /// <see cref="IAsType{T}"/> of text.
    /// </summary>
    private static bool TryCopyGameList(Array source, ref int valuesLeft, out object? copy)
    {
        copy = null;
        valuesLeft -= source.Length;
        if (valuesLeft < 0)
            return false;

        var list = source.Cast<object?>().Select(value => value is IAsType<string> id ? id.AsType() : value).ToArray();
        copy = list;
        return list.All(value => value is null or string || value.GetType().IsPrimitive);
    }

    /// <summary>
    /// How many characters and elements there are in what <see cref="TryCopy(JsValue, int, out object?)"/> copied.
    /// </summary>
    public static long GetSize(object? data)
    {
        return data switch
        {
            string text => text.Length + 1L,
            object?[] list => 1 + list.Sum(GetSize),
            Dictionary<string, object?> record => 1 + record.Sum(property => GetSize(property.Key) + GetSize(property.Value)),
            _ => 1,
        };
    }

    /// <summary>
    /// What <see cref="TryCopy(JsValue, int, out object?)"/> copied, for a script of the engine. Anything else the game has
    /// is given as Jint does it.
    /// </summary>
    public static JsValue Create(Engine engine, object? data)
    {
        switch (data)
        {
            case object?[] list:
                return new JsArray(engine, list.Select(value => Create(engine, value)).ToArray());
            case Dictionary<string, object?> record:
                var instance = new JsObject(engine);
                foreach (var (key, value) in record)
                {
                    instance.FastSetDataProperty(key, Create(engine, value));
                }

                return instance;
            default:
                return JsValue.FromObject(engine, data);
        }
    }
}
