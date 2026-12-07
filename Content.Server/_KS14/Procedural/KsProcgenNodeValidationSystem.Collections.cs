using System.Linq;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private sealed partial class Visitor
    {
        private bool TryCollection(Type type, DataNode node, int depth, out ValidationNode? result)
        {
            result = null;
            if (KsProcgenNativePairSchema.TryTypes(type, out var first, out var second))
            {
                if (node is SequenceDataNode pair && pair.Count == 2)
                    result = new ValidatedSequenceNode(new List<ValidationNode>
                        { Validate(first!, pair[0], depth + 1), Validate(second!, pair[1], depth + 1) });
                else if (node is MappingDataNode pairMap && pairMap.Count == 1)
                {
                    var entry = pairMap.Children.First();
                    var keyValidation = Validate(first!, pairMap.GetKeyNode(entry.Key), depth + 1);
                    if (keyValidation is null)
                    { result = new ErrorNode(node, "InvalidValidationResultNode: Native pair key validator returned null."); return true; }
                    result = new ValidatedMappingNode(new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance)
                        { { keyValidation, Validate(second!, entry.Value, depth + 1) } });
                }
                else result = new ErrorNode(node, "Native pairs require exactly two sequence items or one mapping entry.");
                return true;
            }
            if (type.IsArray)
            {
                result = type.IsSZArray ? Sequence(type.GetElementType()!, node, depth) :
                    new ErrorNode(node, "Scoped validation requires a one-dimensional zero-based native array.");
                return true;
            }
            if (KsProcgenNativeCollectionStorage.TrySequenceType(type, out var elementType, out _))
            {
                result = Sequence(elementType!, node, depth);
                return true;
            }
            if (!KsProcgenNativeCollectionStorage.TryDictionaryType(type, out var keyType, out var valueType)) return false;
            if (node is not MappingDataNode mapping)
            { result = new ErrorNode(node, "Dictionary declaration requires a mapping."); return true; }
            var entries = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) { result = new ErrorNode(node, "Scoped dictionary allowance exhausted."); return true; }
                // A codec can return a node with arbitrary virtual equality/hash behavior.
                // Keep result assembly passive before the outer result-graph check runs.
                var keyValidation = Validate(keyType!, mapping.GetKeyNode(key), depth + 1);
                if (keyValidation is null)
                { result = new ErrorNode(node, "InvalidValidationResultNode: Scoped dictionary key validator returned null."); return true; }
                if (entries.ContainsKey(keyValidation))
                { result = new ErrorNode(node, "InvalidValidationResultKey: Scoped dictionary validator reused a key result object."); return true; }
                entries.Add(keyValidation, Validate(valueType!, value, depth + 1));
            }
            result = new ValidatedMappingNode(entries);
            return true;
        }

        private ValidationNode AbstractPrototypeSequence(Type prototype, DataNode node, int depth)
        {
            // This exact native validator accepts either one ID scalar or a sequence of IDs.
            // Its ordinary scalar ProtoId validator already defines existence/abstract-ID rules.
            var type = typeof(ProtoId<>).MakeGenericType(prototype);
            var codec = typeof(ProtoIdSerializer<>).MakeGenericType(prototype);
            if (node is ValueDataNode)
            {
                if (!spend() || depth > maximumDepth)
                    return new ErrorNode(node, "Scoped prototype array allowance exhausted.");
                return TryCustom(type, node, codec, out var scalar) ? scalar! :
                    new ErrorNode(node, "Scoped prototype array scalar validator is unavailable.");
            }
            return CustomSequence(type, codec, node, depth);
        }

        private ValidationNode CustomSequence(Type element, Type codec, DataNode node, int depth)
        {
            if (node is not SequenceDataNode sequence)
                return new ErrorNode(node, "Custom native collection declaration requires a sequence.");
            var entries = new List<ValidationNode>();
            foreach (var child in sequence)
            {
                if (!spend() || depth + 1 > maximumDepth)
                    return new ErrorNode(node, "Scoped custom collection work/depth allowance exhausted.");
                // These exact native wrappers cast every entry to ValueDataNode and invoke the
                // explicit element validator, including null scalars. Do not replace that contract
                // with the element's default codec, polymorphic dispatch or nullable shortcut.
                if (child is not ValueDataNode)
                {
                    entries.Add(new ErrorNode(child, "Custom native collection entries require scalar nodes."));
                    continue;
                }
                if (!TryCustom(element, child, codec, out var validation))
                {
                    entries.Add(new ErrorNode(child, "Custom native collection element validator is unavailable."));
                    continue;
                }
                entries.Add(validation!);
            }
            return new ValidatedSequenceNode(entries);
        }

        private ValidationNode Sequence(Type element, DataNode node, int depth)
        {
            if (node is not SequenceDataNode sequence) return new ErrorNode(node, "Collection declaration requires a sequence.");
            var entries = new List<ValidationNode>();
            foreach (var child in sequence)
            {
                if (!spend()) return new ErrorNode(node, "Scoped sequence allowance exhausted.");
                entries.Add(Validate(element, child, depth + 1));
            }
            return new ValidatedSequenceNode(entries);
        }
    }
}
