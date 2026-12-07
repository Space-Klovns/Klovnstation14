using Content.Server.NPC;
using System.Collections;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    /// <summary>
    /// Bound accessible declared inputs before a recursive native writer allocates its output tree.
    /// Shared values are charged at every serialized occurrence; only ancestor cycles are rejected.
    /// Native-private fields require an explicit gap observer or fail; opaque codec implementation
    /// state is not a declared graph and is not inspected here.
    /// </summary>
    private void InspectDeclaredStructure(object? value, int depth, HashSet<object> ancestors)
    {
        Spend(depth);
        if (value == null) return;
        var type = value.GetType();
        PrepareArraySerializers(type, depth);
        if (!NeedsStructuralInspection(type)) return;
        var tracked = !type.IsValueType;
        if (tracked && !ancestors.Add(value))
            throw new KsProcgenCapturedPrototypeException("CapturedPrototypeObjectCycle");
        try
        {
            if (value is ComponentRegistry registry)
            {
                foreach (var entry in registry.Values)
                    InspectDeclaredStructure(entry.Component, depth + 1, ancestors);
                return;
            }
            if (value is DictionaryEntry pair)
            {
                InspectDeclaredStructure(pair.Key, depth + 1, ancestors);
                InspectDeclaredStructure(pair.Value, depth + 1, ancestors);
                return;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                // Public values of the known pair type, not private collection storage.
                InspectDeclaredStructure(type.GetProperty("Key")!.GetValue(value), depth + 1, ancestors);
                InspectDeclaredStructure(type.GetProperty("Value")!.GetValue(value), depth + 1, ancestors);
                return;
            }
            if (KsProcgenNativePairSchema.TryRead(value, out var first, out var second))
            {
                InspectDeclaredStructure(first, depth + 1, ancestors);
                InspectDeclaredStructure(second, depth + 1, ancestors);
                return;
            }
            if (value is NPCBlackboard blackboard)
            {
                if (blackboard.ReadOnly) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardState");
                foreach (var entry in blackboard)
                {
                    Spend(depth + 1);
                    if (!KsProcgenBlackboardSchema.AuthoredKey(entry.Key))
                        throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardRuntimeKey", detail: entry.Key);
                    if (entry.Value == null || !KsProcgenBlackboardSchema.TryTypeTag(serialization.ReflectionManager,
                            entry.Value.GetType(), out _))
                        throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedBlackboardEntryType", detail: entry.Key);
                    InspectDeclaredStructure(entry.Value, depth + 1, ancestors);
                }
                return;
            }
            // Data definitions can expose a convenience enumeration unrelated to their native
            // mapping (Solution is one example). Inspect their serialized fields, not that view.
            var definition = KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields);
            if (!definition && value is IEnumerable enumerable)
            {
                foreach (var child in enumerable)
                    InspectDeclaredStructure(child, depth + 1, ancestors);
                return;
            }
            if (!definition) return;
            foreach (var field in fields)
            {
                Spend(depth + 1);
                AuditReaderOnlyCodec(field, depth + 1);
                if (NeedsTimeOffsetAudit(field))
                {
                    var clockMember = FindMember(type, field);
                    if (clockMember == null) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldDeclaration");
                    AuditTimeOffset(field, ReadMember(value, clockMember, field), depth + 1);
                }
                // Scalar storage cannot contain an object cycle or an expanding collection.
                // Avoid reading private engine scalar fields merely to establish that fact.
                if (!NeedsStructuralInspection(field.FieldType)) continue;
                var member = FindMember(type, field);
                if (member == null)
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldDeclaration");
                object? child;
                try { child = ReadMember(value, member, field); }
                catch (KsProcgenCapturedPrototypeException exception) when (
                    exception.Code == "UnsupportedCapturedNonPublicEngineField" && inputPreflightGap != null)
                {
                    // The native writer can read its own private declarations; content cannot.
                    // Retain that limitation in the manifest instead of inspecting private state
                    // or claiming that this field was bounded before native serialization.
                    inputPreflightGap(type.FullName + "|" + field.MemberName + "|" + field.Tag);
                    continue;
                }
                InspectDeclaredStructure(child, depth + 1, ancestors);
            }
        }
        finally
        {
            if (tracked) ancestors.Remove(value);
        }
    }

    private readonly HashSet<Type> _arraySchemaTypes = new();

    /// <summary>Inspect declared types, not private values, to register closed vector-array adapters.</summary>
    private void PrepareArraySerializers(Type declaredType, int depth)
    {
        if (context is not IKsProcgenNativeInputGuardContext) return;
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        if (!_arraySchemaTypes.Add(type)) return;
        Spend(depth);
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum) return;
        if (type.IsArray)
        {
            KsProcgenNativeInputGuard.RegisterArray(context.SerializerProvider, type);
            PrepareArraySerializers(type.GetElementType()!, depth + 1);
            return;
        }
        if (type.IsGenericType)
        {
            if (type.GetGenericTypeDefinition() == typeof(ProtoId<>) ||
                type.GetGenericTypeDefinition() == typeof(EntProtoId<>)) return;
            foreach (var argument in type.GetGenericArguments()) PrepareArraySerializers(argument, depth + 1);
        }
        if (!KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields)) return;
        foreach (var field in fields)
        {
            Spend(depth + 1);
            PrepareArraySerializers(field.FieldType, depth + 1);
        }
    }

    private static bool NeedsStructuralInspection(Type declaredType)
    {
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        if (type == typeof(string) || type.IsPrimitive || type.IsEnum) return false;
        if (KsProcgenNativePairSchema.TryTypes(type, out _, out _)) return true;
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ProtoId<>) ||
                                  type.GetGenericTypeDefinition() == typeof(EntProtoId<>))) return false;
        if (type == typeof(object) || type == typeof(DictionaryEntry) ||
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>) ||
            typeof(IEnumerable).IsAssignableFrom(type)) return true;
        if (!type.IsValueType && !type.IsSealed) return true;
        return KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out _);
    }
}
