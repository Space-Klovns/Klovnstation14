using System.Globalization;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>Shared reference allowance for symbolic preparation and native room/layout audits.</summary>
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
    // Scoped to one synchronous graph observation, never reused across startup/MapInit callbacks.
    private readonly Dictionary<(EntityUid Owner, string Component, string Path), (object Collection, Type Element)> _verifiedScalarSets = new();

    internal bool TryVerify(KsProcgenExtractedMapEntity source, EntityUid ownerUid, IComponentFactory factory,
        out KsProcgenIssue? issue) => entities.System<KsProcgenPreviewOperationSystem>().ObserveRead<KsProcgenExtractedMapEntity>(() =>
        {
            var success = TryVerifyObservedCore(source, ownerUid, factory, out var failure);
            return (success, source, failure);
        }, out _, out issue, operation: "SourceReferenceReadback");

    private bool TryVerifyObservedCore(KsProcgenExtractedMapEntity source, EntityUid ownerUid, IComponentFactory factory,
        out KsProcgenIssue? issue)
    {
        issue = null;
        if (!TryVerifyShapes(source, ownerUid, factory, out issue) ||
            !TryVerifySets(source, ownerUid, factory, out issue)) return false;
        foreach (var location in source.ReferenceLocations)
        {
            if (!work.Spend() || !factory.TryGetRegistration(location.ComponentType, out var registration))
                return Reject(location, out issue);
            if (!entities.TryGetComponent(ownerUid, registration.Type, out var component))
            { _drift = true; return Reject(location, out issue); }
            if (!TryExpected(location, out var expectedType, out var expected) ||
                !TryRead(component, source, ownerUid, location, out var value, out var type, out var setWitness))
                return Reject(location, out issue);
            if (setWitness) continue;
            if ((Nullable.GetUnderlyingType(type!) ?? type) != expectedType)
                return Reject(location, out issue);
            if (location.IsNull && Nullable.GetUnderlyingType(type!) == null) return Reject(location, out issue);
            if (Equals(value, expected)) continue;
            _drift = true;
            return Reject(location, out issue);
        }
        return true;
    }

    private bool TryExpected(KsProcgenMapReferenceLocation location, out Type? type, out object? value)
    {
        value = null;
        type = location.Kind switch
        {
            KsProcgenMapReferenceKind.Entity => typeof(EntityUid),
            KsProcgenMapReferenceKind.NetworkEntity => typeof(NetEntity),
            KsProcgenMapReferenceKind.Map => typeof(MapId),
            _ => null,
        };
        if (type == null) return false;
        if (location.IsNull) return true;
        if (location.Kind == KsProcgenMapReferenceKind.Map)
        {
            if (location.TargetYamlUid != 0 && !HasMapAlias(location.TargetYamlUid)) return false;
            value = location.TargetYamlUid == 0 ? MapId.Nullspace : mapId;
            return true;
        }
        if (!TryEntityAlias(location.TargetYamlUid, out var targetUid)) return false;
        value = location.Kind == KsProcgenMapReferenceKind.Entity
            ? targetUid : targetUid == EntityUid.Invalid ? NetEntity.Invalid : entities.GetNetEntity(targetUid);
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

    private bool TryRead(object component, KsProcgenExtractedMapEntity source, EntityUid owner,
        KsProcgenMapReferenceLocation location, out object? value, out Type? type, out bool setWitness)
    {
        var path = location.Path;
        setWitness = false;
        value = component; type = component.GetType();
        if (!work.Spend(amount: path.Length)) return false;
        if (path.Length == 0) return true;
        if (path[0] != '/') return false;
        var steps = path.Split('/');
        if (steps.Length > 129) return false;
        var includedDepth = 0;
        for (var index = 1; index < steps.Length; index++)
        {
            if (!work.Spend()) return false;
            if (value == null) { _drift = true; return false; }
            if (!KsProcgenNativeCollectionStorage.TryDictionaryRuntimeType(value.GetType(), out _, out _) &&
                !KsProcgenNativeCollectionStorage.IsSequenceRuntimeType(value.GetType()) &&
                KsProcgenIncludedDictionarySchema.TryResolve(value.GetType(), () => work.Spend(), 128 - index - includedDepth,
                    out var includedPath, out _))
            {
                includedDepth += includedPath.Count;
                if (index + includedDepth > 128) return false;
                foreach (var entry in includedPath)
                {
                    if (!work.Spend() || value == null || value.GetType() != entry.OwnerType ||
                        !KsProcgenNativeFieldSchema.TryStorage(entry.OwnerType, entry.Field, () => work.Spend(), out var storage)) return false;
                    value = storage!.GetValue(value);
                }
                if (value == null) { _drift = true; return false; }
            }
            var step = steps[index];
            if (step.Length < 2 || step[1] != ':') return false;
            var key = step[2..].Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (KsProcgenNativePairSchema.TryTypes(value.GetType(), out var firstType, out var secondType))
            {
                var declaredPair = type == null ? null : Nullable.GetUnderlyingType(type) ?? type;
                if (declaredPair != value.GetType() || !KsProcgenNativePairSchema.TryRead(value, out var first, out var second)) return false;
                var element = step[0] == 'k' ? 0 : step[0] == 'v' ? 1 :
                    step[0] == 's' && int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ? position : -1;
                if (element is < 0 or > 1) return false;
                value = element == 0 ? first : second;
                type = element == 0 ? firstType : secondType;
                continue;
            }
            if (step[0] == 's')
            {
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var element) || element < 0) return false;
                if (KsProcgenNativeCollectionStorage.TrySetRuntimeType(value.GetType(), out var setElement))
                {
                    if (type == null || !KsProcgenNativeCollectionStorage.IsSetDeclaration(type) ||
                        index != steps.Length - 1 || !KsProcgenNativeCollectionStorage.ScalarWorldReference(setElement!)) return false;
                    var prefix = path[..path.LastIndexOf('/')];
                    if (!VerifyScalarReferenceSet(value, setElement!, source, owner, location.ComponentType, prefix, allowEmpty: false)) return false;
                    type = setElement; setWitness = true;
                    return true;
                }
                var status = KsProcgenNativeCollectionStorage.TrySequence(value, element, work, out var child, out var elementType);
                if (status != KsProcgenCollectionReadStatus.Found)
                { _drift |= status == KsProcgenCollectionReadStatus.Missing; return false; }
                value = child; type = elementType;
            }
            else if ((step[0] == 'v' || step[0] == 'k') &&
                     KsProcgenNativeCollectionStorage.TryDictionaryRuntimeType(value.GetType(), out var keyType, out var valueType))
            {
                if (!TryKey(keyType!, key, out var typedKey) || typedKey == null) return false;
                var blackboard = value is Content.Server.NPC.NPCBlackboard;
                var status = KsProcgenNativeCollectionStorage.TryDictionary(value, typedKey, work, out var child);
                if (status != KsProcgenCollectionReadStatus.Found)
                { _drift |= status == KsProcgenCollectionReadStatus.Missing; return false; }
                value = step[0] == 'k' ? typedKey : child;
                // Blackboard tags choose a concrete native read type for each entry, rather
                // than the dictionary object's ordinary declared object-value contract.
                type = step[0] == 'k' ? keyType : blackboard ? child?.GetType() : valueType;
            }
            else if (step[0] == 'v')
            {
                if (!TryField(value, key, 0, out value, out type)) return false;
            }
            else return false;
        }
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
            if (text == "invalid" || type == typeof(MapId) && text == "nullspace")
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
        if (!KsProcgenNativeCollectionStorage.SupportsKeyType(type)) return false;
        try { key = serialization.Read(type, new ValueDataNode(text)); return true; }
        catch (Exception) { return false; }
    }
}
