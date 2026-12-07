using System.Collections.Concurrent;
using System.Reflection;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private delegate void ObserveTypedReference(KsProcgenCapturedDataWriter writer, string value);
    private static readonly MethodInfo ObservePrototypeMethod = typeof(KsProcgenCapturedDataWriter)
        .GetMethod(nameof(ObserveNativePrototype), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ObserveEntityPrototypeMethod = typeof(KsProcgenCapturedDataWriter)
        .GetMethod(nameof(ObserveNativeEntityPrototype), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly ConcurrentDictionary<Type, ObserveTypedReference> TypedReferenceObservers = new();

    private static bool NeedsExplicitReferenceObservation(KsProcgenDataFieldSchema field) =>
        field.CustomSerializer != null &&
        (KsProcgenNativeObservedCodec.Matches(Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType, field.CustomSerializer) ||
         KsProcgenNativeCustomSequenceSchema.TryAbstractPrototypeArray(field.FieldType, field.CustomSerializer, out _) ||
         KsProcgenNativeCustomSequenceSchema.TryResolve(field.FieldType, field.CustomSerializer, out var element, out var codec) &&
         KsProcgenNativeObservedCodec.Matches(element!, codec!));

    private void ObserveExplicitReferences(KsProcgenDataFieldSchema field, DataNode node, int depth)
    {
        Spend(depth);
        if (node.IsNull) return;
        if (KsProcgenNativeCustomSequenceSchema.TryAbstractPrototypeArray(field.FieldType, field.CustomSerializer, out var prototype))
        {
            var type = typeof(ProtoId<>).MakeGenericType(prototype!);
            ObserveNativeSequence(type, node, depth);
            return;
        }
        if (KsProcgenNativeCustomSequenceSchema.TryResolve(field.FieldType, field.CustomSerializer, out var element, out _))
        {
            ObserveNativeSequence(element!, node, depth);
            return;
        }
        ObserveNativeScalar(Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType, node, depth);
    }

    private void ObserveNativeSequence(Type element, DataNode node, int depth)
    {
        if (node is not SequenceDataNode sequence)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedReferenceCollection");
        foreach (var child in sequence) ObserveNativeScalar(element, child, depth + 1);
    }

    private void ObserveNativeScalar(Type type, DataNode node, int depth)
    {
        Spend(depth);
        if (node is not ValueDataNode scalar)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedReferenceScalar");
        if (scalar.IsNull) return;
        // Observe the exact encoded image, never a second getter/enumerator read that could yield
        // different values. These known native codecs emit the same scalar as the contextual
        // default writer. Do not replace or mutate any field image while collecting its closure.
        if (type == typeof(ResPath)) WriteObservedScalar(type, new ResPath(scalar.Value));
        else if (type == typeof(EntProtoId)) WriteObservedScalar(type, new EntProtoId(scalar.Value));
        else
            TypedReferenceObservers.GetOrAdd(type, static referenceType =>
            {
                var method = referenceType.GetGenericTypeDefinition() == typeof(ProtoId<>)
                    ? ObservePrototypeMethod : ObserveEntityPrototypeMethod;
                return method.MakeGenericMethod(referenceType.GetGenericArguments()[0]).CreateDelegate<ObserveTypedReference>();
            })(this, scalar.Value);
    }

    private void WriteObservedScalar(Type type, object value)
    {
        _ = serialization.WriteValue(type, value, alwaysWrite: true, context: context);
        Checkpoint();
    }

    private static void ObserveNativePrototype<T>(KsProcgenCapturedDataWriter writer, string value)
        where T : class, IPrototype => writer.WriteObservedScalar(typeof(ProtoId<T>), new ProtoId<T>(value));

    private static void ObserveNativeEntityPrototype<T>(KsProcgenCapturedDataWriter writer, string value)
        where T : IComponent, new() => writer.WriteObservedScalar(typeof(EntProtoId<T>), new EntProtoId<T>(value));
}
