using System.Collections.Concurrent;
using System.Reflection;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;

namespace Content.Server._KS14.Procedural;

/// <summary>The exact public two-item ValueTuple codec; no arbitrary ITuple or private storage.</summary>
internal static class KsProcgenNativePairSchema
{
    private static readonly ConcurrentDictionary<Type, (FieldInfo First, FieldInfo Second)> Fields = new();

    internal static bool TryTypes(Type type, out Type? first, out Type? second)
    {
        first = null; second = null;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ValueTuple<,>)) return false;
        var arguments = type.GetGenericArguments();
        first = arguments[0]; second = arguments[1];
        return true;
    }

    internal static bool IsCodec(Type type, Type? codec) => TryTypes(type, out var first, out var second) &&
        codec?.IsGenericType == true && codec.GetGenericTypeDefinition() == typeof(ValueTupleSerializer<,>) &&
        codec.GetGenericArguments()[0] == first && codec.GetGenericArguments()[1] == second;

    internal static bool TryRead(object value, out object? first, out object? second)
    {
        first = null; second = null;
        var type = value.GetType();
        if (!TryTypes(type, out _, out _)) return false;
        var fields = Fields.GetOrAdd(type, static pair =>
            (pair.GetField("Item1", BindingFlags.Public | BindingFlags.Instance)!,
             pair.GetField("Item2", BindingFlags.Public | BindingFlags.Instance)!));
        first = fields.First.GetValue(value);
        second = fields.Second.GetValue(value);
        return true;
    }
}
