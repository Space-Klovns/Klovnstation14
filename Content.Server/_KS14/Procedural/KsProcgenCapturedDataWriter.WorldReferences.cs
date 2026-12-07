using Content.Server.NPC;
using System.Collections;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private readonly Dictionary<Type, bool> _worldReferenceTypes = new();

    /// <summary>
    /// Inspect actual typed defaults before a custom writer can hide them in a scalar or null node.
    /// This does not discover references in undeclared transient state or arbitrary C# codec logic.
    /// </summary>
    private void InspectWorldDefaults(object? value, int depth, HashSet<object> ancestors)
    {
        Spend(depth);
        if (value == null) return;
        switch (value)
        {
            case EntityUid entityUid:
                if (entityUid != EntityUid.Invalid) RejectWorldDefault();
                return;
            case NetEntity networkEntity:
                if (networkEntity != NetEntity.Invalid) RejectWorldDefault();
                return;
            case MapId mapId:
                if (mapId != MapId.Nullspace) RejectWorldDefault();
                return;
            case EntityCoordinates entityCoordinates:
                if (entityCoordinates.EntityId != EntityUid.Invalid) RejectWorldDefault();
                return;
            case MapCoordinates mapCoordinates:
                if (mapCoordinates.MapId != MapId.Nullspace) RejectWorldDefault();
                return;
        }
        var type = value.GetType();
        if (!MayContainWorldReferences(type, new())) return;
        var tracked = !type.IsValueType;
        if (tracked && !ancestors.Add(value)) return;
        try
        {
            if (value is ComponentRegistry registry)
            {
                foreach (var entry in registry.Values) InspectWorldDefaults(entry.Component, depth + 1, ancestors);
                return;
            }
            if (value is DictionaryEntry pair)
            {
                InspectWorldDefaults(pair.Key, depth + 1, ancestors);
                InspectWorldDefaults(pair.Value, depth + 1, ancestors);
                return;
            }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                InspectWorldDefaults(type.GetProperty("Key")!.GetValue(value), depth + 1, ancestors);
                InspectWorldDefaults(type.GetProperty("Value")!.GetValue(value), depth + 1, ancestors);
                return;
            }
            if (KsProcgenNativePairSchema.TryRead(value, out var first, out var second))
            {
                InspectWorldDefaults(first, depth + 1, ancestors);
                InspectWorldDefaults(second, depth + 1, ancestors);
                return;
            }
            if (value is NPCBlackboard blackboard)
            {
                foreach (var entry in blackboard) InspectWorldDefaults(entry.Value, depth + 1, ancestors);
                return;
            }
            var definition = KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields);
            if (!definition && value is IEnumerable enumerable && value is not string)
            {
                foreach (var child in enumerable) InspectWorldDefaults(child, depth + 1, ancestors);
                return;
            }
            if (!definition)
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedWorldDefaultCodec");
            foreach (var field in fields)
            {
                Spend(depth + 1);
                if (!MayContainWorldReferences(field.FieldType, new())) continue;
                var member = FindMember(type, field);
                if (member == null) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFieldDeclaration");
                InspectWorldDefaults(ReadMember(value, member, field), depth + 1, ancestors);
            }
        }
        finally
        {
            if (tracked) ancestors.Remove(value);
        }
    }

    private static void RejectWorldDefault() =>
        throw new KsProcgenCapturedPrototypeException("CapturedPrototypeWorldReference");

    private bool MayContainWorldReferences(Type declaredType, HashSet<Type> visiting)
    {
        Spend(visiting.Count);
        var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
        // Native enum references are atomic scalars, including abstract System.Enum keys;
        // no enum subtype can contain an entity/map reference field.
        if (type == typeof(Enum) || type.IsEnum) return false;
        if (type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId) ||
            type == typeof(EntityCoordinates) || type == typeof(MapCoordinates) || type == typeof(ComponentRegistry) ||
            type == typeof(object) || type == typeof(DictionaryEntry) || type == typeof(NPCBlackboard)) return true;
        if (_worldReferenceTypes.TryGetValue(type, out var known)) return known;
        if (!visiting.Add(type)) return false;
        bool needed;
        if (type.IsArray) needed = MayContainWorldReferences(type.GetElementType()!, visiting);
        else if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(ProtoId<>) ||
                                      type.GetGenericTypeDefinition() == typeof(EntProtoId<>))) needed = false;
        else if (type.IsInterface || type.IsAbstract) needed = true;
        else if (KsProcgenNativeFieldSchema.TryGetSchema(type, 4096, out var fields))
        {
            needed = !type.IsSealed && !type.IsValueType;
            foreach (var field in fields)
            {
                Spend(visiting.Count);
                needed |= MayContainWorldReferences(field.FieldType, visiting);
            }
        }
        else if (type.IsGenericType)
        {
            needed = false;
            foreach (var argument in type.GetGenericArguments()) needed |= MayContainWorldReferences(argument, visiting);
        }
        else needed = type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);
        visiting.Remove(type);
        // A negative result reached through a recursive declaration is provisional.
        if (needed) _worldReferenceTypes[type] = true;
        return needed;
    }
}
