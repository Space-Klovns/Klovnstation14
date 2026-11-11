using System.Linq;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Validation;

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
                    result = new ValidatedMappingNode(new Dictionary<ValidationNode, ValidationNode>
                        { { Validate(first!, pairMap.GetKeyNode(entry.Key), depth + 1), Validate(second!, entry.Value, depth + 1) } });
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
            var entries = new Dictionary<ValidationNode, ValidationNode>();
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) { result = new ErrorNode(node, "Scoped dictionary allowance exhausted."); return true; }
                entries.Add(Validate(keyType!, mapping.GetKeyNode(key), depth + 1),
                    Validate(valueType!, value, depth + 1));
            }
            result = new ValidatedMappingNode(entries);
            return true;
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
