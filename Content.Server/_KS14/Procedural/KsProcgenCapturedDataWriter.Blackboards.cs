using Content.Server.NPC;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private MappingDataNode WriteBlackboard(object? value, int depth)
    {
        Spend(depth);
        if (value is not NPCBlackboard blackboard || blackboard.ReadOnly)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardState");
        var mapping = new MappingDataNode();
        foreach (var (key, entry) in blackboard)
        {
            Spend(depth + 1);
            if (!KsProcgenBlackboardSchema.AuthoredKey(key))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardRuntimeKey", detail: key);
            if (entry == null || !KsProcgenBlackboardSchema.TryTypeTag(serialization.ReflectionManager, entry.GetType(), out var tag))
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardEntryType", detail: key);
            var type = entry.GetType();
            var node = CaptureWriterOutput(serialization.WriteValue(type, entry, alwaysWrite: true, context: context), depth + 1);
            Complete(type, entry, node, depth + 1);
            if (node.IsNull) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardNullEntry", detail: key);
            node.Tag = tag;
            mapping.Add(key, node);
        }
        return mapping;
    }
}
