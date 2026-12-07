using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.Shared.Serialization.TypeSerializers.Implementations;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;

namespace Content.Server._KS14.Procedural;

/// <summary>Native explicit reference codecs which retain the ordinary scalar format.</summary>
internal static class KsProcgenNativeObservedCodec
{
    internal static bool Matches(Type type, Type codec)
    {
        if (type == typeof(ResPath)) return codec == typeof(ResPathSerializer);
        if (type == typeof(EntProtoId)) return codec == typeof(EntProtoIdSerializer);
        if (!type.IsConstructedGenericType || !codec.IsConstructedGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        var format = codec.GetGenericTypeDefinition();
        if (!(definition == typeof(ProtoId<>) && format == typeof(ProtoIdSerializer<>) ||
              definition == typeof(EntProtoId<>) && format == typeof(EntProtoIdSerializer<>))) return false;
        return type.GetGenericArguments()[0] == codec.GetGenericArguments()[0];
    }
}
