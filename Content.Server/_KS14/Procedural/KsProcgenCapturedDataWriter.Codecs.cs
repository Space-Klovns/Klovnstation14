using System.Linq;
using System.Collections.Concurrent;
using System.Reflection;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private delegate DataNode CustomWrite(ISerializationManager manager, object? value, ISerializationContext context);
    private static readonly MethodInfo CustomWriteMethod = typeof(KsProcgenCapturedDataWriter)
        .GetMethod(nameof(WriteCustom), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<(Type Type, Type Codec), CustomWrite> CustomWriters = new();

    private void AuditReaderOnlyCodec(KsProcgenDataFieldSchema field, int depth)
    {
        Spend(depth);
        var codec = field.CustomSerializer;
        if (codec == null || KsProcgenBlackboardSchema.Matches(field.FieldType, codec)) return;
        var type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
        if (typeof(ITypeWriter<>).MakeGenericType(type).IsAssignableFrom(codec)) return;
        foreach (var contract in codec.GetInterfaces())
        {
            Spend(depth);
            if (!contract.IsConstructedGenericType || contract.GetGenericTypeDefinition() != typeof(ITypeReader<,>) ||
                contract.GetGenericArguments()[0] != type) continue;
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedReaderOnlyCodec",
                detail: field.MemberName + " via " + codec.FullName);
        }
    }

    private DataNode WriteField(KsProcgenDataFieldSchema field, object? value, int depth)
    {
        Checkpoint();
        // Generated native fields unwrap Nullable<T> before invoking an explicit ITypeWriter<T>.
        // Boxing a nonnull nullable already yields T; null bypasses the codec entirely.
        var underlying = Nullable.GetUnderlyingType(field.FieldType);
        var writerType = underlying ?? field.FieldType;
        if (field.CustomSerializer == null ||
            !typeof(ITypeWriter<>).MakeGenericType(writerType).IsAssignableFrom(field.CustomSerializer))
        {
            var node = serialization.WriteValue(field.FieldType, value, alwaysWrite: true, context: context);
            return CaptureWriterOutput(node, depth);
        }
        if (underlying != null && value == null) return ValueDataNode.Null();
        var write = CustomWriters.GetOrAdd((writerType, field.CustomSerializer), static pair =>
            CustomWriteMethod.MakeGenericMethod(pair.Type, pair.Codec).CreateDelegate<CustomWrite>());
        var result = write(serialization, value, context);
        return CaptureWriterOutput(result, depth);
    }

    private static DataNode WriteCustom<T, TCodec>(ISerializationManager manager, object? value, ISerializationContext context)
        where TCodec : ITypeWriter<T> => manager.WriteValue<T, TCodec>((T) value!, alwaysWrite: true, context: context);

    private static bool IsFlagCodec(Type? codec) => KsProcgenFlagCodecSchema.IsCodec(codec);

    // FixtureSerializer's public format is the ordinary ID -> Fixture mapping outside native
    // EntitySerializer grid omission. CompleteCollection verifies exact keys and recursively
    // completes each fixture's shape and collision flags; no opaque encoding is inferred here.
    private static bool CanCompleteCustomCodec(KsProcgenDataFieldSchema field) =>
        KsProcgenConstructionNodeCodec.Matches(field.FieldType, field.CustomSerializer) ||
        KsProcgenFixtureCodec.Matches(field.FieldType, field.CustomSerializer) ||
        KsProcgenNativeCollectionStorage.IsDefaultCollectionCodec(field.FieldType, field.CustomSerializer);

    private static bool IsDictionaryCodec(KsProcgenDataFieldSchema field) =>
        KsProcgenIncludedDictionarySchema.IsDictionaryCodec(field.FieldType, field.CustomSerializer);

    private DataNode WriteFlags(Type codec, object? value)
    {
        if (value is not int mask) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFlagType");
        var flagType = serialization.GetFlagTypeFromTag(codec.GetGenericArguments()[0]);
        var result = new SequenceDataNode();
        if (mask == -1 && Enum.GetName(flagType, Enum.ToObject(flagType, mask)) is { } all)
        { result.Add(new ValueDataNode(all)); return result; }
        for (var index = 0; index < 32; index++)
        {
            var bit = 1 << index;
            if ((mask & bit) == 0) continue;
            var name = Enum.GetName(flagType, Enum.ToObject(flagType, bit));
            if (name == null) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFlagBit");
            result.Add(new ValueDataNode(name));
        }
        return result;
    }
}
