using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Manager.Definition;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenDataFieldSchema(string Tag, string MemberName, Type FieldType, bool Include,
    bool Nullable, Type? CustomSerializer);

/// <summary>Reads public generated declarations and resolves direct storage without engine extensions.</summary>
internal static class KsProcgenNativeFieldSchema
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private delegate IReadOnlyList<KsProcgenDataFieldSchema>? ReadSchema(int maximumFields);
    private static readonly ConcurrentDictionary<Type, Lazy<IReadOnlyList<KsProcgenDataFieldSchema>?>> Schemas = new();
    private static readonly MethodInfo ReadGeneratedMethod = typeof(KsProcgenNativeFieldSchema)
        .GetMethod(nameof(ReadGenerated), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static bool TryGetSchema(Type type, int maximumFields, out IReadOnlyList<KsProcgenDataFieldSchema> fields)
    {
        fields = Array.Empty<KsProcgenDataFieldSchema>();
        if (maximumFields is < 0 or > 4096 || type.ContainsGenericParameters ||
            !typeof(ISerializationGenerated).IsAssignableFrom(type) ||
            !typeof(ISerializationGenerated<>).MakeGenericType(type).IsAssignableFrom(type)) return false;
        // Close our own typed bridge. No engine internals or private engine state are accessed.
        // Native generated metadata builds default instances. Do that once per registered type,
        // not once per field/path lookup; never retain those mutable default values in our schema.
        var declarations = Schemas.GetOrAdd(type, static schemaType => new(() =>
            ReadGeneratedMethod.MakeGenericMethod(schemaType).CreateDelegate<ReadSchema>()(4096))).Value;
        if (declarations == null || declarations.Count > maximumFields) return false;
        fields = declarations;
        return true;
    }

    private static IReadOnlyList<KsProcgenDataFieldSchema>? ReadGenerated<T>(int maximumFields)
        where T : ISerializationGenerated<T>
    {
        // This obsolete public API is also used by native DataDefinition<T>. Keep its inheritance
        // precedence instead of rebuilding a second attribute-based serialization schema.
#pragma warning disable CS0612, CS0618
        var declarations = new List<DataFieldDefinition>();
        T.GetFieldDefinitions(default, declarations);
#pragma warning restore CS0612, CS0618
        if (declarations.Count > maximumFields) return null;
        declarations.Sort((first, second) =>
        {
            var priority = second.Priority.CompareTo(first.Priority);
            return priority != 0 ? priority : string.Compare(second.FieldInfoName, first.FieldInfoName,
                StringComparison.OrdinalIgnoreCase);
        });
        var result = new List<KsProcgenDataFieldSchema>(declarations.Count);
        foreach (var field in declarations)
            result.Add(new(field.Tag ?? field.CamelCasedName, field.FieldInfoName, field.FieldType,
                field.IsIncludeDataField, field.FieldInfoNullable, field.CustomTypeSerializer));
        return result.AsReadOnly();
    }

    internal static bool TryStorage(Type ownerType, KsProcgenDataFieldSchema schema, Func<bool> spend, out FieldInfo? storage)
    {
        storage = null;
        for (var type = ownerType; type != null; type = type.BaseType)
        {
            if (!spend()) return false;
            foreach (var member in type.GetMember(schema.MemberName, Declared))
            {
                if (!spend()) return false;
                if (member is not FieldInfo && member is not PropertyInfo) continue;
                var attribute = member.GetCustomAttribute<DataFieldBaseAttribute>();
                if (schema.Include ? attribute is not IncludeDataFieldAttribute :
                    attribute is not DataFieldAttribute field || (field.Tag ?? DataDefinitionUtility.AutoGenerateTag(member.Name)) != schema.Tag) continue;
                if (member is FieldInfo candidate)
                { if (candidate.FieldType != schema.FieldType) return false; storage = candidate; return true; }
                var property = (PropertyInfo) member;
                if (property.PropertyType != schema.FieldType || property.GetIndexParameters().Length != 0) return false;
                var backing = type.GetField("<" + member.Name + ">k__BackingField", Declared);
                if (backing == null || !backing.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)) return false;
                storage = backing; return true;
            }
        }
        return false;
    }
}
