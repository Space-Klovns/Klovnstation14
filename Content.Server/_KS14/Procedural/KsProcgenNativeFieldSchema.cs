using System.Reflection;
using System.Runtime.CompilerServices;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Manager.Definition;

namespace Content.Server._KS14.Procedural;

/// <summary>Resolves generated field declarations to direct storage, retaining native shadowing/tag rules.</summary>
internal static class KsProcgenNativeFieldSchema
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    internal static bool TryStorage(Type ownerType, KsDataFieldSchema schema, Func<bool> spend, out FieldInfo? storage)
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
