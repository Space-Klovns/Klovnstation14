using Content.Server.NPC;
using Robust.Shared.Reflection;
using Robust.Shared.Serialization.Markdown;

namespace Content.Server._KS14.Procedural;

/// <summary>The exact tagged-value contract consumed by the content NPC blackboard reader.</summary>
internal static class KsProcgenBlackboardSchema
{
    internal static bool AuthoredKey(string key) => !string.Equals(key, NPCBlackboard.Owner, StringComparison.Ordinal);

    internal static bool Matches(Type type, Type? codec) =>
        type == typeof(NPCBlackboard) && codec == typeof(NPCBlackboardSerializer);

    internal static bool TryEntryType(IReflectionManager reflection, DataNode node, out Type? type)
    {
        type = null;
        return !node.IsNull && node.Tag?.StartsWith("!type:", StringComparison.Ordinal) == true &&
            reflection.TryLooseGetType(node.Tag[6..], out type) && Concrete(type);
    }

    internal static bool TryTypeTag(IReflectionManager reflection, Type type, out string? tag)
    {
        tag = null;
        // These are native loose-type aliases. System.Boolean/System.Single do not necessarily
        // occur in the content reflection assembly inventory, so use the reader's own aliases.
        var name = type == typeof(bool) ? "Bool" : type == typeof(byte) ? "Byte" :
            type == typeof(sbyte) ? "SByte" : type == typeof(float) ? "Single" :
            type == typeof(double) ? "Double" : type == typeof(string) ? "String" : type.FullName;
        if (name == null || !Concrete(type) || !reflection.TryLooseGetType(name, out var resolved) ||
            resolved != type || reflection.YamlTypeTagLookup(type, name) != type) return false;
        tag = "!type:" + name;
        return true;
    }

    private static bool Concrete(Type type) => !type.IsAbstract && !type.IsInterface &&
        !type.ContainsGenericParameters && !type.IsPointer && !type.IsByRef;
}
