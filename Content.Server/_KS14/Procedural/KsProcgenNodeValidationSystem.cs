using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Reflection;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

internal interface IKsProcgenNullObservationContext : ISerializationContext
{
    void ObserveNull(Type declaredType, ValidatedValueNode validation);
}

internal interface IKsProcgenWorldDefaultPolicyContext : ISerializationContext
{
    ValidationNode ValidateWorldDefault(Type worldType, DataNode node);
}

/// <summary>Scoped declaration validation using public codecs, without engine validation hooks.</summary>
public sealed partial class KsProcgenNodeValidationSystem : EntitySystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private IReflectionManager _reflection = default!;
    [Dependency] private IDependencyCollection _dependencies = default!;

    internal ValidationNode Validate(Type type, DataNode node, ISerializationContext context, Func<bool> spend,
        int maximumDepth)
    {
        bool SpendObserved()
        {
            _readOperations.ReadCheckpoint();
            return spend();
        }
        ValidationNode FailedInput(DataNode source, string code)
        {
            // A rejected input may itself be cyclic or an unknown node subclass. Keep location
            // marks on a passive scalar anchor rather than retaining that graph in diagnostics.
            var anchor = new ValueDataNode(string.Empty) { Start = source.Start, End = source.End };
            var error = new ErrorNode(anchor, $"{code}: Scoped validation requires private bounded unchanged input.");
            return new KsProcgenValidationSnapshot(error, new() { error });
        }
        ValidationNode ValidateOwned()
        {
            if (!KsProcgenValidationInput.TryCapture(node, SpendObserved, maximumDepth, out var input, out var failure))
                return FailedInput(node ?? ValueDataNode.Null(), failure!);
            var result = new Visitor(this, context, SpendObserved, maximumDepth).Validate(type, input!.Root, 0);
            failure = input.CheckUnchanged(SpendObserved);
            if (failure == "ValidationInputChanged")
                throw new KsProcgenCapturedPrototypeException(failure,
                    detail: "A native validator changed its private declared input; its observations cannot certify the original image.");
            if (failure != null) return FailedInput(input.Root, failure);
            return CheckResult(result, input.Root, SpendObserved, maximumDepth);
        }
        var observed = _readOperations.ObserveRead<ValidationNode>(() => (true, ValidateOwned(), null),
            out var validation, out var issue, operation: "ScopedNodeValidation");
        // Ordinary invalid nodes retain their original structured validation tree and observers.
        // Only a failed read boundary replaces that result with an explicit invalid node.
        return observed ? validation! : FailedInput(node ?? ValueDataNode.Null(), issue!.Code);
    }

    private sealed partial class Visitor(KsProcgenNodeValidationSystem owner, ISerializationContext context,
        Func<bool> spend, int maximumDepth)
    {
        private readonly SerializationManager.SerializerProvider _customCodecs = new(owner._serialization);

        public ValidationNode Validate(Type declaredType, DataNode node, int depth, Type? customCodec = null,
            bool? nullable = null)
        {
            if (!spend() || depth > maximumDepth || maximumDepth is < 0 or > 128)
                return new ErrorNode(node, "Scoped declaration validation work/depth allowance exhausted.");
            var underlying = Nullable.GetUnderlyingType(declaredType);
            var type = underlying ?? declaredType;
            if (node.IsNull)
            {
                if (!(nullable ?? (underlying != null || !type.IsValueType)))
                    return new ErrorNode(node, "Non-nullable declared field contained a null value.");
                var validation = new ValidatedValueNode(node);
                (context as IKsProcgenNullObservationContext)?.ObserveNull(declaredType, validation);
                return validation;
            }
            // The construction codec's mapping reader/validator forwards to ordinary
            // IGraphNodeEntity dispatch. Keep that recursion scoped instead of delegating an
            // entire nested definition to an unmetered native validation call.
            if (node is MappingDataNode && KsProcgenConstructionNodeCodec.Matches(type, customCodec)) customCodec = null;
            if (node.Tag?.StartsWith("!type:", StringComparison.Ordinal) == true)
            {
                var concrete = owner._reflection.YamlTypeTagLookup(type, node.Tag[6..]);
                if (concrete == null) return new ErrorNode(node, "Unknown or incompatible scoped !type tag.");
                type = concrete;
            }
            if (context is IKsProcgenWorldDefaultPolicyContext worldPolicy &&
                (type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId)))
            {
                var policy = CheckResult(worldPolicy.ValidateWorldDefault(type, node), node, spend, maximumDepth);
                if (!policy.Valid) return policy;
            }
            // These exact public codecs use the ordinary native collection shape. Keep recursive
            // validation inside this scoped visitor so nested references share observers/work.
            if (KsProcgenFixtureCodec.Matches(type, customCodec)) return Fixtures(node, depth);
            if (KsProcgenNativeCollectionStorage.IsDefaultCollectionCodec(type, customCodec))
                return Validate(type, node, depth + 1, nullable: nullable);
            if (KsProcgenNativeCustomSequenceSchema.TryAbstractPrototypeArray(type, customCodec, out var prototype))
                return AbstractPrototypeSequence(prototype!, node, depth);
            if (KsProcgenNativeCustomSequenceSchema.TryResolve(type, customCodec, out var element, out var elementCodec))
                return CustomSequence(element!, elementCodec!, node, depth);
            if (type == typeof(int) && KsProcgenFlagCodecSchema.IsCodec(customCodec) && node is SequenceDataNode flagSequence)
                return FlagSequence(customCodec!, flagSequence, depth);
            if (KsProcgenBlackboardSchema.Matches(type, customCodec)) return Blackboard(node, depth);
            if (customCodec != null && TryCustom(type, node, customCodec, out var custom)) return custom!;
            if (type == typeof(ComponentRegistry)) return Registry(node, depth);
            if (TryContext(type, node, out var observed)) return observed!;
            if (TryCollection(type, node, depth, out var collection)) return collection!;
            if (!KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields))
                return NativeValidate(type, node);
            if (KsProcgenIncludedDictionarySchema.TryResolve(type, spend, maximumDepth - depth,
                    out var includedPath, out var includedDictionary))
            {
                if (node is not MappingDataNode includedMapping)
                    return new ErrorNode(node, "Included dictionary declaration requires a mapping.");
                foreach (var key in includedMapping.Keys)
                {
                    if (!spend()) return new ErrorNode(node, "Scoped included dictionary allowance exhausted.");
                    if (includedMapping.GetKeyNode(key).Tag != null)
                        return new ErrorNode(node, "Tagged keys in an included dictionary require an explicit native read adapter.");
                }
                return Validate(includedDictionary!, node, depth + includedPath.Count);
            }
            if (node is not MappingDataNode mapping)
                return NativeValidate(type, node);
            var result = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) return new ErrorNode(mapping, "Scoped declaration field allowance exhausted.");
                var matches = new List<KsProcgenDataFieldSchema>();
                if (!FindFields(type, fields, key, depth, matches))
                    return new ErrorNode(mapping, "Scoped include-field declaration allowance exhausted.");
                if (matches.Count == 0)
                {
                    result.Add(new FieldNotFoundErrorNode(mapping.GetKeyNode(key), type), new InconclusiveNode(value));
                    continue;
                }
                if (matches.Count != 1)
                {
                    result.Add(new ValidatedValueNode(mapping.GetKeyNode(key)),
                        new ErrorNode(value, "Ambiguous included field in scoped declaration."));
                    continue;
                }
                var field = matches[0];
                result.Add(new ValidatedValueNode(mapping.GetKeyNode(key)),
                    Validate(field.FieldType, value, depth + 1, customCodec: field.CustomSerializer, nullable: field.Nullable));
            }
            return new ValidatedMappingNode(result);
        }

        private ValidationNode NativeValidate(Type type, DataNode node)
        {
            var result = owner._serialization.ValidateNode(type, node, context: context);
            owner._readOperations.ReadCheckpoint();
            return result;
        }

        private bool FindFields(Type type, IReadOnlyList<KsProcgenDataFieldSchema> fields, string tag,
            int depth, List<KsProcgenDataFieldSchema> matches)
        {
            if (depth > maximumDepth || !spend()) return false;
            foreach (var field in fields)
            {
                if (!spend()) return false;
                if (!field.Include && field.Tag == tag) matches.Add(field);
            }
            // A flattened value must have exactly one declaration owner. Direct fields do
            // not hide conflicting included world-reference slots from scoped validation.
            foreach (var field in fields)
            {
                if (!spend()) return false;
                if (!field.Include) continue;
                if (field.CustomSerializer != null)
                    return false; // A custom collapsed mapping cannot be inferred from field tags.
                var includedType = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
                if (!KsProcgenNativeFieldSchema.TryGetSchema(includedType, 4096, out var included) ||
                    !FindFields(includedType, included, tag, depth + 1, matches)) return false;
            }
            return true;
        }
    }
}
