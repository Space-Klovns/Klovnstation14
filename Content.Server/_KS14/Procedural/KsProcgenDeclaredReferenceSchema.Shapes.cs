using Content.Server.NPC;
using System.Linq;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenDeclaredReferenceSchema
{
    private readonly HashSet<KsProcgenMapReferenceShape> _shapes = new();
    internal IReadOnlyList<KsProcgenMapReferenceShape> ReferenceShapes => Array.AsReadOnly(_shapes.ToArray());

    private bool RecordShape(Type declared, Type resolved, DataNode node, string path, bool readable, int depth)
    {
        // Construction's scalar alias and mapping form must attest the same loaded concrete
        // node, even when that node contains prototype IDs rather than live world identities.
        var containsReferences = typeof(Content.Shared.Construction.IGraphNodeEntity).IsAssignableFrom(declared) ||
            MayContainDeclaredReferences(resolved, new(), depth);
        if (!spend()) return false;
        if (!containsReferences) return true;
        var kind = KsProcgenMapReferenceShapeKind.Object;
        int? count = null;
        if (KsProcgenNativePairSchema.TryTypes(resolved, out _, out _))
        {
            kind = KsProcgenMapReferenceShapeKind.Pair;
            if (!node.IsNull)
            {
                if (!(node is SequenceDataNode pair && pair.Count == 2 || node is MappingDataNode map && map.Count == 1)) return false;
                count = 2;
            }
        }
        else if (TryDictionary(resolved, out _, out _))
        {
            kind = KsProcgenMapReferenceShapeKind.Dictionary;
            if (!node.IsNull)
            {
                if (node is not MappingDataNode map) return false;
                count = map.Count;
            }
        }
        else if (KsProcgenNativeCollectionStorage.TrySequenceType(resolved, out var element, out var ordered))
        {
            // Scalar sets use complete order-independent membership contracts, including native deduplication.
            if (!ordered && KsProcgenNativeCollectionStorage.ScalarWorldReference(element!)) return true;
            kind = ordered ? KsProcgenMapReferenceShapeKind.Sequence : KsProcgenMapReferenceShapeKind.Set;
            if (!node.IsNull)
            {
                if (node is not SequenceDataNode sequence) return false;
                count = sequence.Count;
                // Nonempty unordered object graphs have no supported source-to-storage correspondence.
                if (!ordered && count != 0) return false;
            }
        }
        else if (path.Length == 0 && !node.IsNull) return true; // Component membership is audited separately.
        if (!readable) return false;
        return _shapes.Add(new(component, path, kind, TypeName(declared),
            kind == KsProcgenMapReferenceShapeKind.Object && !node.IsNull ? TypeName(resolved) : null, node.IsNull, count));
    }

    private bool MayContainDeclaredReferences(Type type, HashSet<Type> visited, int depth)
    {
        if (!spend() || depth > maximumDepth) return true;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId)) return true;
        if (type.IsPrimitive || type.IsEnum || type == typeof(Enum) || type == typeof(string) || type == typeof(decimal)) return false;
        if (type == typeof(EntProtoId) || type == typeof(ResPath) || type == typeof(SpriteSpecifier) ||
            type == typeof(SpriteSpecifier.Rsi) || type == typeof(SpriteSpecifier.Texture) ||
            type == typeof(SpriteSpecifier.EntityPrototype) || type == typeof(SoundSpecifier) ||
            type == typeof(SoundPathSpecifier) || type == typeof(SoundCollectionSpecifier)) return false;
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ProtoId<>) ||
            type.GetGenericTypeDefinition() == typeof(EntProtoId<>))) return false;
        if (!visited.Add(type)) return false;
        if (KsProcgenNativePairSchema.TryTypes(type, out var first, out var second))
            return MayContainDeclaredReferences(first!, visited, depth + 1) || MayContainDeclaredReferences(second!, visited, depth + 1);
        if (TryDictionary(type, out var key, out var value))
            return MayContainDeclaredReferences(key!, visited, depth + 1) || MayContainDeclaredReferences(value!, visited, depth + 1);
        if (KsProcgenNativeCollectionStorage.TrySequenceType(type, out var element, out _))
            return MayContainDeclaredReferences(element!, visited, depth + 1);
        if (type == typeof(object) || type == typeof(NPCBlackboard) || type.IsInterface || type.IsAbstract) return true;
        if (!KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields))
            return MayContainReferences(type, new(), depth);
        // Generated serialized fields only: Component.Owner and transient caches are not load-image slots.
        foreach (var field in fields)
            if (!spend() || MayContainDeclaredReferences(field.FieldType, visited, depth + 1)) return true;
        return false;
    }

    private static string TypeName(Type type) => type.FullName ?? type.Name;
}
