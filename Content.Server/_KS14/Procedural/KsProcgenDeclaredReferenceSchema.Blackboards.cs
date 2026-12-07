using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenDeclaredReferenceSchema
{
    private bool WalkBlackboard(Type declaredType, DataNode node, string path, bool readable, int depth)
    {
        if (!readable || !spend() || !node.IsNull && node is not MappingDataNode) return false;
        if (!_shapes.Add(new(component, path, KsProcgenMapReferenceShapeKind.Dictionary,
                TypeName(declaredType), null, node.IsNull, node.IsNull ? null : (node as MappingDataNode)?.Count))) return false;
        if (node.IsNull) return true;
        if (node is not MappingDataNode mapping) return false;
        foreach (var (key, value) in mapping.Children)
        {
            if (!spend() || !KsProcgenBlackboardSchema.AuthoredKey(key) || mapping.GetKeyNode(key).Tag != null || mapping.GetKeyNode(key).IsNull ||
                !KsProcgenBlackboardSchema.TryEntryType(reflection, value, out var type) ||
                !Walk(type!, value, path + "/v:" + Escape(key), readable, depth + 1)) return false;
        }
        return true;
    }
}
