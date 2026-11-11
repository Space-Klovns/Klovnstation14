using System.Reflection;
using System.Runtime.ExceptionServices;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Manager.Definition;
using Robust.Shared.Prototypes;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private static MemberInfo? FindMember(Type ownerType, KsProcgenDataFieldSchema field)
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var type = ownerType; type != null; type = type.BaseType)
        foreach (var member in type.GetMember(field.MemberName, declared))
        {
            var attribute = AttributeFor(member);
            if (field.Include ? attribute is IncludeDataFieldAttribute : attribute is DataFieldAttribute data &&
                (data.Tag ?? DataDefinitionUtility.AutoGenerateTag(member.Name)) == field.Tag) return member;
        }
        return null;
    }

    private static DataFieldBaseAttribute? AttributeFor(MemberInfo? member) =>
        member?.GetCustomAttribute<DataFieldBaseAttribute>();

    private static object? ReadMember(object owner, MemberInfo member)
    {
        // Public engine accessors and content declarations are allowed; private engine runtime
        // storage is not a compatibility mechanism. Never change a setter or backing field here.
        if (owner is TransformComponent transform && member.DeclaringType == typeof(TransformComponent) && member.Name == "_parent")
            return transform.ParentUid;
        if (owner is Container container && member.DeclaringType == typeof(Container) && member.Name == "_containerList")
            return container.ContainedEntities;
        var content = member.DeclaringType?.Assembly.GetName().Name?.StartsWith("Content.", StringComparison.Ordinal) == true;
        return member switch
        {
            FieldInfo field when field.IsPublic || content => field.GetValue(owner),
            PropertyInfo property when property.GetIndexParameters().Length == 0 &&
                (property.GetMethod?.IsPublic == true || content && property.GetMethod != null) => ReadProperty(owner, property),
            _ => throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedNonPublicEngineField",
                detail: member.DeclaringType?.FullName + "." + member.Name),
        };
    }

    private static object? ReadProperty(object owner, PropertyInfo property)
    {
        try { return property.GetValue(owner); }
        catch (TargetInvocationException exception) when (exception.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private bool NeedsCompletion(Type declaredType, HashSet<Type> visiting)
    {
        Spend(visiting.Count);
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        // System.Enum is abstract, but its native codec is an atomic enum-reference scalar.
        // It cannot hide derived input-only fields. In particular, BUI interface dictionaries
        // use Enum keys and do not require private access to their engine-owned storage.
        if (type == typeof(Enum) || type.IsEnum) return false;
        if (_needsCompletion.TryGetValue(type, out var known)) return known;
        if (!visiting.Add(type)) return false;
        bool needed;
        if (type == typeof(ComponentRegistry) || type == typeof(object)) needed = true;
        else if (type.IsArray) needed = NeedsCompletion(type.GetElementType()!, visiting);
        // A convenience IEnumerable<T> does not override a native data-definition contract.
        // Its declared fields can require completion even when T itself is an atomic scalar.
        else if (type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type) &&
                 !KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out _))
        {
            needed = false;
            foreach (var argument in type.GetGenericArguments()) needed |= NeedsCompletion(argument, visiting);
        }
        else if (type.IsInterface || type.IsAbstract) needed = true;
        else if (KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields))
        {
            needed = !type.IsSealed && !type.IsValueType;
            foreach (var field in fields)
            {
                var attribute = AttributeFor(FindMember(type, field));
                if (attribute == null || attribute.ReadOnly || IsFlagCodec(field.CustomSerializer) ||
                    NeedsCompletion(field.FieldType, visiting)) needed = true;
            }
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() != typeof(ProtoId<>) &&
                 type.GetGenericTypeDefinition() != typeof(EntProtoId<>))
        {
            // An opaque generic wrapper may contain input-only data even when it is not an
            // IEnumerable. Detect the requirement and reject an unknown encoding instead of
            // silently trusting its ordinary writer to preserve nested configuration.
            needed = false;
            foreach (var argument in type.GetGenericArguments()) needed |= NeedsCompletion(argument, visiting);
        }
        else needed = type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);
        visiting.Remove(type);
        // A negative result reached through a recursive declaration is provisional: another
        // field on its ancestor can still establish a completion requirement for that cycle.
        if (needed) _needsCompletion[type] = true;
        return needed;
    }
}
