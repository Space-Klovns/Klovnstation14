using System.Globalization;
using System.Reflection;
using Robust.Shared.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Utility;
using Robust.Shared.Map;
using Robust.Shared.Reflection;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Independently reconciles authored typed slots with validator observations before allocation.
/// It reads declaration metadata and source nodes, never constructs a component or a world ID.
/// </summary>
internal sealed class KsProcgenDeclaredReferenceSchema(ISerializationManager serialization, IReflectionManager reflection,
    string component, Func<bool> spend, int maximumDepth)
{
    private readonly HashSet<KsProcgenMapReferenceLocation> _declared = new();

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
        var kind = type == typeof(EntityUid) ? KsProcgenMapReferenceKind.Entity :
            type == typeof(NetEntity) ? KsProcgenMapReferenceKind.NetworkEntity :
            type == typeof(MapId) ? KsProcgenMapReferenceKind.Map : (KsProcgenMapReferenceKind?) null;
        if (kind != null)
        {
            if (!readable || node is not ValueDataNode scalar) return false;
            var uid = 0;
            if (node.IsNull)
            { if (nullable == null) return false; }
            else if (scalar.Value != "invalid" &&
                (!int.TryParse(scalar.Value, NumberStyles.None, CultureInfo.InvariantCulture, out uid) || uid < 1)) return false;
            return _declared.Add(new(component, kind.Value, uid, path, IsNull: node.IsNull));
        }
        if (node.IsNull) return true;
        // These native codecs encode resources/prototype IDs, never live world identities.
        // Resolve !type tags first so an unknown subtype cannot inherit this exemption.
        if (type == typeof(ResPath) || type == typeof(SpriteSpecifier) || type == typeof(SpriteSpecifier.Rsi) ||
            type == typeof(SpriteSpecifier.Texture) || type == typeof(SpriteSpecifier.EntityPrototype) ||
            type == typeof(SoundSpecifier) || type == typeof(SoundPathSpecifier) || type == typeof(SoundCollectionSpecifier)) return true;
        if (TryDictionary(type, out var keyType, out var valueType))
        {
            if (node is not MappingDataNode mapping) return false;
            var nativeStorage = readable && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>);
            foreach (var (key, value) in mapping.Children)
            {
                if (!spend()) return false;
                var escaped = Escape(key);
                if (!Walk(keyType!, mapping.GetKeyNode(key), path + "/k:" + escaped, nativeStorage, depth + 1) ||
                    !Walk(valueType!, value, path + "/v:" + escaped, nativeStorage, depth + 1)) return false;
            }
            return true;
        }
        if (TrySequence(type, out var elementType))
        {
            if (node is not SequenceDataNode sequence) return false;
            var nativeStorage = readable && (type.IsArray && type.GetArrayRank() == 1 ||
                type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>));
            for (var index = 0; index < sequence.Count; index++)
                if (!Walk(elementType!, sequence[index], path + "/s:" + index.ToString(CultureInfo.InvariantCulture), nativeStorage, depth + 1)) return false;
            return true;
        }
        if (serialization is SerializationManager native && native.KsTryGetFieldSchema(type, 4096, out _))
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
        if (!spend() || depth > maximumDepth || serialization is not SerializationManager native ||
            !native.KsTryGetFieldSchema(type, 4096, out var fields)) return false;
        var found = 0;
        foreach (var field in fields)
        {
            if (!spend()) return false;
            if (field.Include || field.Tag != tag) continue;
            found++; fieldType = field.FieldType;
            stored = field.CustomSerializer == null && KsProcgenNativeFieldSchema.TryStorage(type, field, spend, out _);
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
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || !visited.Add(type)) return false;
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
    {
        keyType = null; valueType = null;
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        if (definition != typeof(Dictionary<,>) && definition != typeof(IDictionary<,>) && definition != typeof(IReadOnlyDictionary<,>)) return false;
        var arguments = type.GetGenericArguments(); keyType = arguments[0]; valueType = arguments[1]; return true;
    }

    private static bool TrySequence(Type type, out Type? elementType)
    {
        elementType = null;
        if (type.IsArray) { elementType = type.GetElementType(); return true; }
        if (!type.IsGenericType) return false;
        var definition = type.GetGenericTypeDefinition();
        if (definition != typeof(List<>) && definition != typeof(HashSet<>) && definition != typeof(IList<>) &&
            definition != typeof(IReadOnlyList<>) && definition != typeof(ISet<>)) return false;
        elementType = type.GetGenericArguments()[0]; return true;
    }

    private static string Escape(string key) => key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
