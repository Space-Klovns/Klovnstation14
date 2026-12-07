using Content.Server.NPC;
using System.Collections;
using System.Reflection;
using System.Threading;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Completes native prototype images with declared input-only values and complete flag masks.
/// Native codecs remain authoritative for ordinary fields; opaque custom formats are never guessed.
/// </summary>
internal sealed partial class KsProcgenCapturedDataWriter(ISerializationManager serialization,
    ISerializationContext context, int maximumNodes, int maximumDepth, CancellationToken cancellationToken = default,
    Action<string>? inputPreflightGap = null, Action<int>? captureTraversalWork = null, Action? readCheckpoint = null)
{
    private int _visited;
    private readonly Dictionary<Type, bool> _needsCompletion = new();

    public DataNode Write(Type type, object? value)
    {
        var guardedContext = context as IKsProcgenNativeInputGuardContext;
        var previous = guardedContext?.InputGuard;
        if (guardedContext != null) guardedContext.InputGuard = new(ReserveNativeCollection, inspect: InspectNativeCollection);
        try
        {
            InspectDeclaredStructure(value, 0, new(ReferenceEqualityComparer.Instance));
            InspectWorldDefaults(value, 0, new(ReferenceEqualityComparer.Instance));
            var node = CaptureWriterOutput(serialization.WriteValue(type, value, alwaysWrite: true, context: context), 0);
            Complete(type, value, node, 0);
            return node;
        }
        finally
        {
            if (guardedContext != null) guardedContext.InputGuard = previous;
        }
    }

    private void InspectNativeCollection(object value, int depth)
    {
        // Native writers expose their public collection input here, including collections held
        // behind engine-private fields. Recheck before allocating that collection's output tree;
        // no private parent storage is read and unresolved parent preflight gaps remain explicit.
        InspectDeclaredStructure(value, depth, new(ReferenceEqualityComparer.Instance));
        InspectWorldDefaults(value, depth, new(ReferenceEqualityComparer.Instance));
    }

    private void ReserveNativeCollection(long nodes, int depth)
    {
        Spend(depth);
        if (nodes < 0 || nodes > maximumNodes - _visited)
            throw new KsProcgenCapturedPrototypeException("PrototypeCaptureTraversalBudget");
        captureTraversalWork?.Invoke((int) nodes);
        _visited += (int) nodes;
    }

    private void Checkpoint()
    {
        cancellationToken.ThrowIfCancellationRequested();
        readCheckpoint?.Invoke();
    }

    private void Spend(int depth)
    {
        Checkpoint();
        if (depth > maximumDepth || _visited >= maximumNodes)
            throw new KsProcgenCapturedPrototypeException("PrototypeCaptureTraversalBudget");
        captureTraversalWork?.Invoke(1);
        _visited++;
    }

    private void Complete(Type declaredType, object? value, DataNode node, int depth)
    {
        Spend(depth);
        if (value == null) return;
        var type = value.GetType();
        if (type == typeof(NPCBlackboard))
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardCodec");
        if (node.IsNull)
        {
            if (NeedsCompletion(type, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedNullShape");
            return;
        }
        if (value is ComponentRegistry registry)
        {
            if (node is not SequenceDataNode components || components.Count != registry.Count)
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedRegistryShape");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var child in components)
            {
                Spend(depth + 1);
                if (child is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var name) ||
                    !seen.Add(name.Value) || !registry.TryGetValue(name.Value, out var entry))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedRegistryShape");
                if (KsProcgenNativeFieldSchema.TryGetSchema(entry.Component.GetType(), 4096, out var componentFields))
                {
                    var tags = new HashSet<string>(StringComparer.Ordinal);
                    CollectIncludedTags(entry.Component, componentFields, tags, depth + 1);
                    if (tags.Contains("type"))
                        throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedRegistryFieldConflict");
                }
                Complete(entry.Component.GetType(), entry.Component, component, depth + 1);
                if (!component.TryGet<ValueDataNode>("type", out var retainedName) || retainedName.Value != name.Value)
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedRegistryShape");
            }
            return;
        }
        if (KsProcgenNativePairSchema.TryTypes(type, out var firstType, out var secondType))
        {
            if (node is not SequenceDataNode pair || pair.Count != 2 ||
                !KsProcgenNativePairSchema.TryRead(value, out var first, out var second))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedPairShape");
            Complete(firstType!, first, pair[0], depth + 1);
            Complete(secondType!, second, pair[1], depth + 1);
            return;
        }
        if (CompleteCollection(declaredType, value, node, depth)) return;
        if (!KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields))
        {
            if (NeedsCompletion(type, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCustomCodec", detail: type.FullName);
            return;
        }
        if (node is not MappingDataNode mapping)
        {
            if (NeedsCompletion(type, new()))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCustomCodec", detail: type.FullName + " -> " + node.GetType().Name);
            return;
        }
        CheckIncludedOwnership(value, fields, depth);
        foreach (var field in fields)
        {
            Spend(depth + 1);
            var member = FindMember(type, field);
            var attribute = AttributeFor(member);
            if (attribute == null) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldDeclaration");
            var flags = IsFlagCodec(field.CustomSerializer);
            var timeOffset = NeedsTimeOffsetAudit(field);
            var flagCollection = KsProcgenFlagCodecSchema.Collection(field.FieldType, field.CustomSerializer, out _);
            var complete = attribute.ReadOnly || flags || flagCollection || timeOffset || NeedsCompletion(field.FieldType, new());
            var observe = NeedsExplicitReferenceObservation(field);
            if (!complete)
            {
                if (!observe) continue;
                if (field.Include || !mapping.TryGet(field.Tag, out var encoded))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedReferenceFieldShape");
                ObserveExplicitReferences(field, encoded, depth + 1);
                continue;
            }
            var fieldValue = ReadMember(value, member!, field);
            if (KsProcgenBlackboardSchema.Matches(field.FieldType, field.CustomSerializer))
            {
                if (field.Include) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardInclude");
                mapping[field.Tag] = WriteBlackboard(fieldValue, depth + 1);
                continue;
            }
            if (flagCollection)
            {
                mapping[field.Tag] = WriteFlagCollection(field, fieldValue, depth + 1);
                continue;
            }
            if (timeOffset)
            {
                AuditTimeOffset(field, fieldValue, depth + 1);
                if (attribute.ReadOnly) mapping[field.Tag] = WriteField(field, fieldValue, depth + 1);
                if (!mapping.TryGet(field.Tag, out var clockNode))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedTimeOffsetEncoding", detail: field.MemberName);
                AuditTimeOffset(field, fieldValue, depth + 1, encoded: clockNode);
                continue;
            }
            if (field.Include)
            {
                CompleteIncluded(field, fieldValue, mapping, depth);
                continue;
            }
            if (flags)
            {
                mapping[field.Tag] = fieldValue == null && Nullable.GetUnderlyingType(field.FieldType) == typeof(int)
                    ? ValueDataNode.Null() : WriteFlags(field.CustomSerializer!, fieldValue);
                continue;
            }
            if (attribute.ReadOnly) mapping[field.Tag] = WriteField(field, fieldValue, depth + 1);
            if (!mapping.TryGet(field.Tag, out var fieldNode))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldShape");
            if (field.CustomSerializer != null && fieldValue != null && NeedsCompletion(fieldValue.GetType(), new()) &&
                !CanCompleteCustomCodec(field))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedCustomCodec",
                    detail: type.FullName + "." + field.MemberName + " via " + field.CustomSerializer.FullName);
            Complete(field.FieldType, fieldValue, fieldNode, depth + 1);
            if (observe) ObserveExplicitReferences(field, fieldNode, depth + 1);
        }
    }
}
