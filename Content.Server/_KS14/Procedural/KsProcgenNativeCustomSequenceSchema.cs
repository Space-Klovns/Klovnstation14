using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;

namespace Content.Server._KS14.Procedural;

/// <summary>Exact native sequence codecs whose entries use a declared scalar codec.</summary>
internal static class KsProcgenNativeCustomSequenceSchema
{
    internal static bool TryAbstractPrototypeArray(Type type, Type? codec, out Type? prototype)
    {
        prototype = null;
        if (type != typeof(string[]) || codec?.IsConstructedGenericType != true || codec.ContainsGenericParameters ||
            codec.GetGenericTypeDefinition() != typeof(AbstractPrototypeIdArraySerializer<>)) return false;
        prototype = codec.GetGenericArguments()[0];
        return true;
    }

    internal static bool TryResolve(Type type, Type? codec, out Type? element, out Type? elementCodec)
    {
        element = null; elementCodec = null;
        if (codec?.IsConstructedGenericType != true || codec.ContainsGenericParameters) return false;
        var definition = codec.GetGenericTypeDefinition();
        if (definition != typeof(CustomArraySerializer<,>) && definition != typeof(CustomListSerializer<,>) &&
            definition != typeof(CustomQueueSerializer<,>) && definition != typeof(CustomHashSetSerializer<,>)) return false;
        var arguments = codec.GetGenericArguments();
        if (definition == typeof(CustomArraySerializer<,>))
        {
            if (!type.IsSZArray || type.GetElementType() != arguments[0]) return false;
        }
        else
        {
            if (!type.IsConstructedGenericType) return false;
            var shape = type.GetGenericTypeDefinition();
            if (definition == typeof(CustomListSerializer<,>) && shape != typeof(List<>) ||
                definition == typeof(CustomQueueSerializer<,>) && shape != typeof(Queue<>) ||
                definition == typeof(CustomHashSetSerializer<,>) && shape != typeof(HashSet<>) ||
                type.GetGenericArguments()[0] != arguments[0]) return false;
        }
        element = arguments[0]; elementCodec = arguments[1];
        return true;
    }
}
