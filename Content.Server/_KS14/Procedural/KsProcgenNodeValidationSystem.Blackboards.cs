using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Validation;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    private sealed partial class Visitor
    {
        private ValidationNode Blackboard(DataNode node, int depth)
        {
            if (node is not MappingDataNode mapping)
                return new ErrorNode(node, "NPC blackboards require a tagged-value mapping.");
            var entries = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend() || depth + 1 > maximumDepth)
                    return new ErrorNode(node, "Scoped blackboard work/depth allowance exhausted.");
                var keyNode = mapping.GetKeyNode(key);
                if (!KsProcgenBlackboardSchema.AuthoredKey(key) || keyNode.Tag != null || keyNode.IsNull ||
                    !KsProcgenBlackboardSchema.TryEntryType(owner._reflection, value, out var type))
                    return new ErrorNode(value, "UnsupportedBlackboardEntry: An explicit native concrete type and non-null value are required.");
                // The reader's public Validate helper does not implement ITypeValidator and
                // native dispatch otherwise falls back to the empty NPCBlackboard definition.
                // Follow its exact typed-entry contract through this bounded scoped visitor.
                entries.Add(new ValidatedValueNode(keyNode), Validate(type!, value, depth + 1, nullable: false));
            }
            return new ValidatedMappingNode(entries);
        }
    }
}
