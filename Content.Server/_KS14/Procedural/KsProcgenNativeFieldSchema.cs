using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Manager.Definition;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenDataFieldSchema(string Tag, string MemberName, Type FieldType, bool Include,
    bool Nullable, Type? CustomSerializer);

/// <summary>Reads public generated declarations and admits public fields or content-owned direct storage.</summary>
internal static class KsProcgenNativeFieldSchema
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private const int MaximumSchemaReadDepth = 64;
    [ThreadStatic] private static HashSet<Type>? _readingSchemas;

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
        // Native generated metadata builds default instances. Publish successful immutable metadata,
        // not a retained mutable default or a permanent failure from one capture attempt. PublicationOnly
        // also avoids cross-type Lazy locks when native constructors request another type's schema.
        var declarations = Schemas.GetOrAdd(type, static schemaType => new(() =>
            ReadGeneratedMethod.MakeGenericMethod(schemaType).CreateDelegate<ReadSchema>()(4096),
            LazyThreadSafetyMode.PublicationOnly)).Value;
        if (declarations == null || declarations.Count > maximumFields) return false;
        fields = declarations;
        return true;
    }

    private static IReadOnlyList<KsProcgenDataFieldSchema>? ReadGenerated<T>(int maximumFields)
        where T : ISerializationGenerated<T>
    {
        var reading = _readingSchemas ??= new();
        if (reading.Count >= MaximumSchemaReadDepth)
            throw new KsProcgenCapturedPrototypeException("PrototypeFieldSchemaDepthBudget");
        if (!reading.Add(typeof(T)))
            throw new KsProcgenCapturedPrototypeException("RecursivePrototypeFieldSchema");
        try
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
        finally
        {
            reading.Remove(typeof(T));
            if (reading.Count == 0) _readingSchemas = null;
        }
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
                {
                    if (candidate.FieldType != schema.FieldType || !CanReadField(candidate)) return false;
                    storage = candidate;
                    return true;
                }
                var property = (PropertyInfo) member;
                return property.PropertyType == schema.FieldType && IsContentMember(property) &&
                    TryPropertyStorage(ownerType, property, spend, out storage);
            }
        }
        return false;
    }
    internal static bool IsContentMember(MemberInfo member) =>
        member.DeclaringType?.Assembly.GetName().Name?.StartsWith("Content.", StringComparison.Ordinal) == true;

    internal static bool CanReadField(FieldInfo field) => field.IsPublic || IsContentMember(field);

    /// <summary>Resolve the exact virtual dispatch target before selecting content-owned passive storage.</summary>
    internal static bool TryPropertyStorage(Type ownerType, PropertyInfo property, Func<bool> spend, out FieldInfo? storage)
    {
        storage = null;
        if (!spend() || property.GetIndexParameters().Length != 0 || property.GetMethod is not { } getter ||
            property.DeclaringType?.IsAssignableFrom(ownerType) != true) return false;
        if (getter.IsVirtual)
        {
            var root = getter.GetBaseDefinition();
            MethodInfo? selected = null;
            for (var type = ownerType; type != null && selected == null; type = type.BaseType)
            {
                if (!spend()) return false;
                foreach (var method in type.GetMethods(Declared))
                {
                    if (!spend()) return false;
                    if (!method.IsVirtual || method.GetBaseDefinition() != root) continue;
                    selected = method; break;
                }
            }
            if (selected == null) return false;
            getter = selected;
        }
        if (!getter.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false) || getter.DeclaringType == null) return false;
        PropertyInfo? selectedProperty = null;
        foreach (var candidate in getter.DeclaringType.GetProperties(Declared))
        {
            if (!spend()) return false;
            if (candidate.GetMethod != getter) continue;
            selectedProperty = candidate; break;
        }
        // Covariant/custom encodings need their own adapter; never substitute another field type.
        if (selectedProperty == null || !IsContentMember(selectedProperty) ||
            selectedProperty.PropertyType != property.PropertyType ||
            selectedProperty.GetIndexParameters().Length != 0) return false;
        if (!spend()) return false;
        var backing = getter.DeclaringType.GetField("<" + selectedProperty.Name + ">k__BackingField", Declared);
        if (backing == null || backing.FieldType != property.PropertyType ||
            !backing.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)) return false;
        storage = backing; return true;
    }

}
