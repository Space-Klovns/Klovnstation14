using Robust.Shared.Serialization.TypeSerializers.Implementations.Generic;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenIncludedDictionaryField(Type OwnerType, KsProcgenDataFieldSchema Field);

/// <summary>
/// Native default or explicit DictionarySerializer format, flattened through sole include fields.
/// Sibling fields would consume the same keys; arbitrary collapsed codecs have no inferred shape.
/// </summary>
internal static class KsProcgenIncludedDictionarySchema
{
    internal static bool IsDictionaryCodec(Type type, Type? codec)
    {
        // Restrict implicit codecs to the exact declared native dictionary shapes. An arbitrary
        // IDictionary implementation or a custom codec does not establish this flattened format.
        if (codec == null) return KsProcgenNativeCollectionStorage.TryDictionaryType(type, out _, out _);
        return codec.IsGenericType && codec.GetGenericTypeDefinition() == typeof(DictionarySerializer<,>) &&
            KsProcgenNativeCollectionStorage.IsDefaultCollectionCodec(type, codec);
    }

    internal static bool TryResolve(Type type, Func<bool> spend, int maximumDepth,
        out IReadOnlyList<KsProcgenIncludedDictionaryField> path, out Type? dictionaryType)
    {
        path = []; dictionaryType = null;
        var fields = new List<KsProcgenIncludedDictionaryField>();
        var visited = new HashSet<Type>();
        for (var depth = 0; depth <= maximumDepth; depth++)
        {
            if (!spend() || !visited.Add(type) ||
                !KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var schema) ||
                schema.Count != 1 || !schema[0].Include) return false;
            var field = schema[0];
            fields.Add(new(type, field));
            if (IsDictionaryCodec(field.FieldType, field.CustomSerializer))
            {
                path = fields.AsReadOnly(); dictionaryType = field.FieldType;
                return true;
            }
            if (field.CustomSerializer != null) return false;
            type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
        }
        return false;
    }
}
