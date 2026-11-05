using System.Collections;
using System.Globalization;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>One cumulative allowance for initial and final audits of a complete room/layout attempt.</summary>
internal sealed class KsProcgenReferenceReadbackWork
{
    internal const int DefaultMaximum = 262_144;
    private readonly int _maximum;
    private readonly CancellationToken _cancellationToken;
    private readonly KsProcgenSourceWorkLedger? _sourceWork;
    internal int Used { get; private set; }
    internal bool Exhausted { get; private set; }

    internal KsProcgenReferenceReadbackWork(int maximum = DefaultMaximum, CancellationToken cancellationToken = default,
        KsProcgenSourceWorkLedger? sourceWork = null)
    {
        if (maximum is < 0 or > 4_194_304) throw new ArgumentOutOfRangeException(nameof(maximum));
        _maximum = maximum; _cancellationToken = cancellationToken; _sourceWork = sourceWork;
    }

    internal bool Spend(int amount = 1)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        if (Exhausted || amount < 0 || amount > _maximum - Used ||
            _sourceWork?.Spend(KsProcgenSourceWorkKind.ReferenceReadback, amount) == false)
        { Exhausted = true; return false; }
        Used += amount;
        return true;
    }
}

/// <summary>
/// Reads only authored reference slots. No whole-component serialization, setter, deserialization
/// hook or arbitrary property getter runs. A small set of known pure native reference accessors is
/// permitted; unsupported representations fail closed.
/// </summary>
internal sealed partial class KsProcgenReferenceReadback(
    ISerializationManager serialization, IEntityManager entities, KsProcgenExtractedRoomEntities room,
    EntityUid frameUid, MapId mapId, IReadOnlyDictionary<int, EntityUid> members, KsProcgenReferenceReadbackWork work)
{
    private bool _drift;

    internal bool TryVerify(KsProcgenExtractedMapEntity source, EntityUid ownerUid, IComponentFactory factory,
        out KsProcgenIssue? issue)
    {
        issue = null;
        foreach (var location in source.ReferenceLocations)
        {
            if (!work.Spend() || !factory.TryGetRegistration(location.ComponentType, out var registration))
                return Reject(location, out issue);
            if (!entities.TryGetComponent(ownerUid, registration.Type, out var component))
            { _drift = true; return Reject(location, out issue); }
            if (!TryRead(component, location.Path, out var value, out var type)) return Reject(location, out issue);
            var expectedType = location.Kind switch
            {
                KsProcgenMapReferenceKind.Entity => typeof(EntityUid),
                KsProcgenMapReferenceKind.NetworkEntity => typeof(NetEntity),
                KsProcgenMapReferenceKind.Map => typeof(MapId),
                _ => null,
            };
            if ((Nullable.GetUnderlyingType(type!) ?? type) != expectedType)
                return Reject(location, out issue);
            object? expected;
            if (location.IsNull)
            {
                if (Nullable.GetUnderlyingType(type!) == null) return Reject(location, out issue);
                expected = null;
            }
            else if (location.Kind == KsProcgenMapReferenceKind.Map)
            {
                if (location.TargetYamlUid != 0 && !HasMapAlias(location.TargetYamlUid)) return Reject(location, out issue);
                expected = location.TargetYamlUid == 0 ? MapId.Nullspace : mapId;
            }
            else
            {
                if (!TryEntityAlias(location.TargetYamlUid, out var targetUid)) return Reject(location, out issue);
                expected = location.Kind == KsProcgenMapReferenceKind.Entity
                    ? targetUid : targetUid == EntityUid.Invalid ? NetEntity.Invalid : entities.GetNetEntity(targetUid);
            }
            if (Equals(value, expected)) continue;
            _drift = true;
            return Reject(location, out issue);
        }
        return true;
    }

    private bool Reject(KsProcgenMapReferenceLocation location, out KsProcgenIssue? issue)
    {
        issue = new(work.Exhausted ? "RoomInstantiationReferenceBudget" : _drift ?
                "RoomInstantiationReferenceDrift" : "RoomInstantiationReferenceUnsupported",
            $"Authored reference {location.ComponentType}{location.Path} could not be verified within its native copy scope.");
        return false;
    }

    private bool TryEntityAlias(int sourceUid, out EntityUid targetUid)
    {
        targetUid = EntityUid.Invalid;
        if (sourceUid == 0) return true;
        if (sourceUid == room.Room.GridYamlUid) { targetUid = frameUid; return true; }
        return members.TryGetValue(sourceUid, out targetUid);
    }

    private bool HasMapAlias(int sourceUid)
    {
        foreach (var source in room.Entities)
        foreach (var reference in source.References)
        {
            if (!work.Spend()) return false;
            if (reference.Kind == KsProcgenMapReferenceKind.Map && reference.TargetYamlUid == sourceUid) return true;
        }
        return false;
    }

    private bool TryRead(object component, string path, out object? value, out Type? type)
    {
        value = component; type = component.GetType();
        if (!work.Spend(amount: path.Length) || path.Length == 0 || path[0] != '/') return false;
        var steps = path.Split('/');
        if (steps.Length > 129) return false;
        for (var index = 1; index < steps.Length; index++)
        {
            if (!work.Spend()) return false;
            if (value == null) { _drift = true; return false; }
            var step = steps[index];
            if (step.Length < 2 || step[1] != ':') return false;
            var key = step[2..].Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (step[0] == 's')
            {
                if (value is not IList list || !TryListElement(value.GetType(), out var elementType) ||
                    !int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var element) || element < 0) return false;
                if (element >= list.Count) { _drift = true; return false; }
                value = list[element]; type = elementType;
            }
            else if (value is IDictionary dictionary && (step[0] == 'v' || step[0] == 'k'))
            {
                if (!TryDictionaryTypes(value.GetType(), out var keyType, out var valueType) ||
                    !TryKey(keyType!, key, out var typedKey) || typedKey == null || !work.Spend(amount: dictionary.Count)) return false;
                if (!dictionary.Contains(typedKey)) { _drift = true; return false; }
                value = step[0] == 'k' ? typedKey : dictionary[typedKey]; type = step[0] == 'k' ? keyType : valueType;
            }
            else if (step[0] == 'v')
            {
                if (!TryField(value, key, 0, out value, out type)) return false;
            }
            else return false;
        }
        return true;
    }

    private static bool TryListElement(Type type, out Type? elementType)
    {
        elementType = null;
        if (type.IsArray && type.GetArrayRank() == 1) { elementType = type.GetElementType(); return true; }
        // A custom IList may have arbitrary indexer behavior; native List<T> is direct storage.
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(List<>)) return false;
        elementType = type.GetGenericArguments()[0];
        return true;
    }

    private static bool TryDictionaryTypes(Type type, out Type? keyType, out Type? valueType)
    {
        keyType = null; valueType = null;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Dictionary<,>)) return false;
        var arguments = type.GetGenericArguments(); keyType = arguments[0]; valueType = arguments[1];
        return true;
    }

    private bool TryKey(Type type, string text, out object? key)
    {
        key = null;
        if (!work.Spend()) return false;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) { key = text; return true; }
        if (type == typeof(EntityUid) || type == typeof(NetEntity) || type == typeof(MapId))
        {
            if (text == "invalid")
            {
                key = type == typeof(EntityUid) ? (object) EntityUid.Invalid : type == typeof(NetEntity) ? NetEntity.Invalid : MapId.Nullspace;
                return true;
            }
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var sourceUid) || sourceUid < 1) return false;
            if (type == typeof(MapId)) { if (!HasMapAlias(sourceUid)) return false; key = mapId; return true; }
            if (!TryEntityAlias(sourceUid, out var targetUid)) return false;
            key = type == typeof(EntityUid) ? targetUid : entities.GetNetEntity(targetUid);
            return true;
        }
        // Only scalar native keys. Never invoke a user component's serializer or construction hook.
        if (!type.IsPrimitive && !type.IsEnum && type != typeof(EntProtoId) &&
            !(type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ProtoId<>))) return false;
        try { key = serialization.Read(type, new ValueDataNode(text)); return true; }
        catch (Exception) { return false; }
    }
}
