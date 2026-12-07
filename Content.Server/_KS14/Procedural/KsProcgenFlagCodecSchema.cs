using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Procedural;

internal static class KsProcgenFlagCodecSchema
{
    internal static bool IsCodec(Type? codec) => codec?.IsConstructedGenericType == true &&
        codec.GetGenericTypeDefinition() == typeof(FlagSerializer<>);

    internal static bool Collection(Type type, Type? codec, out Type? flagCodec)
    {
        flagCodec = null;
        if (!KsProcgenNativeCustomSequenceSchema.TryResolve(type, codec, out var element, out var scalar) ||
            element != typeof(int) || !IsCodec(scalar)) return false;
        flagCodec = scalar;
        return true;
    }
}
