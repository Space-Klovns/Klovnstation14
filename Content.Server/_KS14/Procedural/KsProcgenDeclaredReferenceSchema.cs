using Content.Server.NPC;
using System.Globalization;
using System.Reflection;
using System.Linq;
using Robust.Shared.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Utility;
using Robust.Shared.Map;
using Robust.Shared.Reflection;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Independently reconciles authored typed slots with validator observations before allocation.
/// It reads generated declaration metadata and source nodes, never allocates a world entity or ID.
/// </summary>
internal sealed partial class KsProcgenDeclaredReferenceSchema(IReflectionManager reflection,
    string component, Func<bool> spend, int maximumDepth)
{
    private readonly HashSet<KsProcgenMapReferenceLocation> _declared = new();
    private readonly HashSet<KsProcgenMapReferenceSet> _sets = new();
    internal IReadOnlyList<KsProcgenMapReferenceSet> ReferenceSets => Array.AsReadOnly(_sets.ToArray());

    internal IReadOnlyList<KsProcgenMapReferenceLocation> ReferenceLocations => Array.AsReadOnly(_declared.ToArray());

    // Effective images combine separately validated captured defaults and raw authored overrides.
    // Describe their supported storage slots without rerunning arbitrary component validators on
    // shared cached nodes. Preparation independently reconciles the resulting contract again.
    internal bool TryDescribe(Type type, MappingDataNode source) => Walk(type, source, string.Empty, readable: true, depth: 0);

    internal bool TryInspect(Type type, MappingDataNode source, IReadOnlyList<KsProcgenMapReferenceLocation> observed)
    {
        if (!Walk(type, source, string.Empty, readable: true, depth: 0)) return false;
        var actual = new HashSet<KsProcgenMapReferenceLocation>();
        foreach (var location in observed)
        { if (!spend() || !actual.Add(location)) return false; }
        return actual.SetEquals(_declared);
    }

    private bool Walk(Type declaredType, DataNode node, string path, bool readable, int depth)
    {
        if (!spend() || depth > maximumDepth) return false;
        var nullable = Nullable.GetUnderlyingType(declaredType);
        var type = nullable ?? declaredType;
        if (node.Tag?.StartsWith("!type:", StringComparison.Ordinal) == true)
        {
            var concrete = reflection.YamlTypeTagLookup(type, node.Tag[6..]);
            if (concrete == null) return false;
            type = concrete;
        }
        if (type == typeof(Content.Shared.Construction.IGraphNodeEntity) && node is ValueDataNode && !node.IsNull)
        {
            // Only the construction scalar codec admits this format; scoped validation verifies
            // its applicability and ID first. Its reader always constructs StaticNodeEntity.
            return readable && _shapes.Add(new(component, path, KsProcgenMapReferenceShapeKind.Object,
                TypeName(declaredType), TypeName(typeof(Content.Shared.Construction.NodeEntities.StaticNodeEntity)), false, null));
        }
        if (type == typeof(NPCBlackboard)) return WalkBlackboard(declaredType, node, path, readable, depth);
        var kind = type == typeof(EntityUid) ? KsProcgenMapReferenceKind.Entity :
            type == typeof(NetEntity) ? KsProcgenMapReferenceKind.NetworkEntity :
            type == typeof(MapId) ? KsProcgenMapReferenceKind.Map : (KsProcgenMapReferenceKind?) null;
        if (kind != null)
        {
            if (!readable || node is not ValueDataNode scalar) return false;
            var uid = 0;
            if (node.IsNull)
            { if (nullable == null) return false; }
            else if (!KsProcgenSourceReferenceDefaults.IsDefault(kind.Value, scalar) &&
                (!int.TryParse(scalar.Value, NumberStyles.None, CultureInfo.InvariantCulture, out uid) || uid < 1)) return false;
            return _declared.Add(new(component, kind.Value, uid, path, IsNull: node.IsNull));
        }
        if (KsProcgenNativeCollectionStorage.IsSetDeclaration(type) &&
            KsProcgenNativeCollectionStorage.TrySequenceType(type, out var setElement, out _) &&
            KsProcgenNativeCollectionStorage.ScalarWorldReference(setElement!))
        {
            if (!readable) return false;
            var underlyingElement = Nullable.GetUnderlyingType(setElement!) ?? setElement;
            var setKind = underlyingElement == typeof(EntityUid) ? KsProcgenMapReferenceKind.Entity :
                underlyingElement == typeof(NetEntity) ? KsProcgenMapReferenceKind.NetworkEntity : KsProcgenMapReferenceKind.Map;
            if (!_sets.Add(new(component, path, setKind, Nullable.GetUnderlyingType(setElement!) != null, node.IsNull))) return false;
        }
        if (!RecordShape(declaredType, type, node, path, readable, depth)) return false;
        if (node.IsNull) return true;
        // The native System.Enum codec is an atomic enum-reference scalar, despite Enum being
        // abstract. UI/multipart-machine dictionary keys cannot hide a live world reference.
        // Resolve !type tags first so this exemption never accepts an unknown subtype.
        if (type == typeof(Enum)) return node is ValueDataNode;
        // These native codecs encode resources/prototype IDs, never live world identities.
        // Resolve !type tags first so an unknown subtype cannot inherit this exemption.
        if (type == typeof(ResPath) || type == typeof(SpriteSpecifier) || type == typeof(SpriteSpecifier.Rsi) ||
            type == typeof(SpriteSpecifier.Texture) || type == typeof(SpriteSpecifier.EntityPrototype) ||
            type == typeof(SoundSpecifier) || type == typeof(SoundPathSpecifier) || type == typeof(SoundCollectionSpecifier)) return true;
        if (KsProcgenIncludedDictionarySchema.TryResolve(type, spend, maximumDepth - depth,
                out var includedPath, out var includedDictionary))
        {
            foreach (var entry in includedPath)
            {
                if (!spend()) return false;
                readable &= KsProcgenNativeFieldSchema.TryStorage(entry.OwnerType, entry.Field, spend, out _);
            }
            if (node is not MappingDataNode includedMapping) return false;
            foreach (var key in includedMapping.Keys)
                if (!spend() || includedMapping.GetKeyNode(key).Tag != null) return false;
            return Walk(includedDictionary!, node, path, readable, depth + includedPath.Count);
        }
        if (KsProcgenNativePairSchema.TryTypes(type, out var first, out var second))
        {
            if (node is SequenceDataNode pair && pair.Count == 2)
                return Walk(first!, pair[0], path + "/s:0", readable, depth + 1) &&
                    Walk(second!, pair[1], path + "/s:1", readable, depth + 1);
            if (node is not MappingDataNode pairMap || pairMap.Count != 1) return false;
            var entry = pairMap.Children.First();
            var key = pairMap.GetKeyNode(entry.Key);
            var stored = readable && key.Tag == null && !key.IsNull;
            return Walk(first!, key, path + "/k:" + Escape(entry.Key), stored, depth + 1) &&
                Walk(second!, entry.Value, path + "/v:" + Escape(entry.Key), stored, depth + 1);
        }
        if (TryDictionary(type, out var keyType, out var valueType))
        {
            if (node is not MappingDataNode mapping) return false;
            var nativeStorage = readable && KsProcgenNativeCollectionStorage.SupportsKeyType(keyType!);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) return false;
                var escaped = Escape(key);
                var keyNode = mapping.GetKeyNode(key);
                // Native dictionary readers reconstruct plain scalar keys. A tagged/null key
                // cannot authorize a reference slot whose interpretation depends on that metadata.
                var entryStorage = nativeStorage && keyNode.Tag == null && !keyNode.IsNull;
                if (!Walk(keyType!, keyNode, path + "/k:" + escaped, entryStorage, depth + 1) ||
                    !Walk(valueType!, value, path + "/v:" + escaped, entryStorage, depth + 1)) return false;
            }
            return true;
        }
        if (KsProcgenNativeCollectionStorage.TrySequenceType(type, out var elementType, out var ordered))
        {
            if (node is not SequenceDataNode sequence) return false;
            var scalarSet = !ordered && KsProcgenNativeCollectionStorage.IsSetDeclaration(type) &&
                KsProcgenNativeCollectionStorage.ScalarWorldReference(elementType!);
            var nativeStorage = readable && (ordered || scalarSet);
            for (var index = 0; index < sequence.Count; index++)
                if (!Walk(elementType!, sequence[index], path + "/s:" + index.ToString(CultureInfo.InvariantCulture), nativeStorage, depth + 1)) return false;
            return true;
        }
        if (KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out _))
        {
            if (node is not MappingDataNode mapping) return !MayContainReferences(type, new(), depth);
            foreach (var (key, value) in mapping.Children)
            {
                if (!FindField(type, key, 0, out var fieldType, out var stored) ||
                    !Walk(fieldType!, value, path + "/v:" + Escape(key), readable && stored, depth + 1)) return false;
            }
            return true;
        }
        return !MayContainReferences(type, new(), depth);
    }

    private bool FindField(Type type, string tag, int depth, out Type? fieldType, out bool stored)
    {
        fieldType = null; stored = false;
        if (!spend() || depth > maximumDepth ||
            !KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields)) return false;
        var found = 0;
        foreach (var field in fields)
        {
            if (!spend()) return false;
            if (field.Include || field.Tag != tag) continue;
            found++; fieldType = field.FieldType;
            stored = (field.CustomSerializer == null || KsProcgenNativeCollectionStorage.IsDefaultCollectionCodec(field.FieldType, field.CustomSerializer) ||
                KsProcgenBlackboardSchema.Matches(field.FieldType, field.CustomSerializer) ||
                KsProcgenConstructionNodeCodec.Matches(field.FieldType, field.CustomSerializer) ||
                KsProcgenFixtureCodec.Matches(field.FieldType, field.CustomSerializer)) &&
                (KsProcgenNativeReferenceAccess.Supports(type, field) ||
                KsProcgenNativeFieldSchema.TryStorage(type, field, spend, out _));
        }
        if (found != 0) return found == 1;
        foreach (var field in fields)
        {
            if (!spend()) return false;
            if (!field.Include || !FindField(Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType, tag, depth + 1,
                    out var includedType, out var includedStorage)) continue;
            found++; fieldType = includedType;
            stored = includedStorage && field.CustomSerializer == null && KsProcgenNativeFieldSchema.TryStorage(type, field, spend, out _);
        }
        return found == 1;
    }

    private bool MayContainReferences(Type type, HashSet<Type> visited, int depth)
    {
        if (!spend() || depth > maximumDepth) return true;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId)) return true;
        if (type.IsPrimitive || type.IsEnum || type == typeof(Enum) || type == typeof(string) || type == typeof(decimal) || !visited.Add(type)) return false;
        if (type == typeof(object) || type.IsInterface || type.IsAbstract) return true;
        if (type.IsArray) return MayContainReferences(type.GetElementType()!, visited, depth + 1);
        for (var current = type; current != null; current = current.BaseType)
        foreach (var field in current.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (!spend() || MayContainReferences(field.FieldType, visited, depth + 1)) return true;
        }
        return false;
    }

    private static bool TryDictionary(Type type, out Type? keyType, out Type? valueType)
        => KsProcgenNativeCollectionStorage.TryDictionaryType(type, out keyType, out valueType);

    private static string Escape(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
