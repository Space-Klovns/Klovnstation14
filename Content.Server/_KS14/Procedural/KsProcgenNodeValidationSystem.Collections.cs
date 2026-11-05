using System.Collections.Frozen;
using System.Collections.Immutable;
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
            if (type.IsArray)
            {
                result = type.GetArrayRank() == 1 ? Sequence(type.GetElementType()!, node, depth) :
                    new ErrorNode(node, "Scoped validation does not support multidimensional array references.");
                return true;
            }
            if (!type.IsGenericType) return false;
            var definition = type.GetGenericTypeDefinition();
            var arguments = type.GetGenericArguments();
            if (definition == typeof(List<>) || definition == typeof(IReadOnlyList<>) ||
                definition == typeof(IReadOnlyCollection<>) || definition == typeof(ImmutableList<>) ||
                definition == typeof(Queue<>) || definition == typeof(HashSet<>) || definition == typeof(SortedSet<>) ||
                definition == typeof(ImmutableHashSet<>) || definition == typeof(FrozenSet<>))
            {
                result = Sequence(arguments[0], node, depth);
                return true;
            }
            if (definition != typeof(Dictionary<,>) && definition != typeof(SortedDictionary<,>) &&
                definition != typeof(IReadOnlyDictionary<,>) && definition != typeof(FrozenDictionary<,>)) return false;
            if (node is not MappingDataNode mapping)
            { result = new ErrorNode(node, "Dictionary declaration requires a mapping."); return true; }
            var entries = new Dictionary<ValidationNode, ValidationNode>();
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) { result = new ErrorNode(node, "Scoped dictionary allowance exhausted."); return true; }
                entries.Add(Validate(arguments[0], mapping.GetKeyNode(key), depth + 1),
                    Validate(arguments[1], value, depth + 1));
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
