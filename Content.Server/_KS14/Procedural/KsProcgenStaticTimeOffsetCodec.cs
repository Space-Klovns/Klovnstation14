using System.Globalization;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Procedural;

/// <summary>The native prototype/pre-init time-offset reader can preserve only zero or nullable null.</summary>
internal static class KsProcgenStaticTimeOffsetCodec
{
    internal static bool Matches(Type type, Type? codec) => codec == typeof(TimeOffsetSerializer) &&
        (Nullable.GetUnderlyingType(type) ?? type) == typeof(TimeSpan);

    internal static bool Sequence(Type type, Type? codec, out Type? element)
    {
        element = null;
        if (!KsProcgenNativeCustomSequenceSchema.TryResolve(type, codec, out var entry, out var entryCodec) ||
            !Matches(entry!, entryCodec)) return false;
        element = entry; return true;
    }

    internal static bool EncodedZero(DataNode node) => node is ValueDataNode { IsNull: false } scalar &&
        double.TryParse(scalar.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var seconds) &&
        double.IsFinite(seconds) && seconds == 0;
}
