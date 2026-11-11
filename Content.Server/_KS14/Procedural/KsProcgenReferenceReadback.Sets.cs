using System.Globalization;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenReferenceReadback
{
    internal bool TryVerifySets(KsProcgenExtractedMapEntity source, EntityUid owner, IComponentFactory factory,
        out KsProcgenIssue? issue)
    {
        issue = null;
        foreach (var set in source.ReferenceSets)
        {
            var location = new KsProcgenMapReferenceLocation(set.ComponentType, set.Kind, 0, set.Path);
            if (!work.Spend() || !factory.TryGetRegistration(set.ComponentType, out var registration)) return Reject(location, out issue);
            if (!entities.TryGetComponent(owner, registration.Type, out var component))
            { _drift = true; return Reject(location, out issue); }
            if (!TryRead(component, source, owner, location, out var value, out var type, out var witness) || witness || type == null ||
                !KsProcgenNativeCollectionStorage.IsSetDeclaration(type) ||
                !KsProcgenNativeCollectionStorage.TrySequenceType(type, out var element, out _)) return Reject(location, out issue);
            var underlying = Nullable.GetUnderlyingType(element!) ?? element;
            var expectedType = set.Kind switch
            {
                KsProcgenMapReferenceKind.Entity => typeof(EntityUid),
                KsProcgenMapReferenceKind.NetworkEntity => typeof(NetEntity),
                KsProcgenMapReferenceKind.Map => typeof(MapId),
                _ => null,
            };
            if (underlying != expectedType || (Nullable.GetUnderlyingType(element!) != null) != set.NullableElements)
                return Reject(location, out issue);
            if (set.IsNull)
            {
                if (value == null) continue;
                _drift = true; return Reject(location, out issue);
            }
            if (value == null) { _drift = true; return Reject(location, out issue); }
            if (!VerifyScalarReferenceSet(value, element!, source, owner, set.ComponentType, set.Path, allowEmpty: true))
                return Reject(location, out issue);
        }
        return true;
    }

    /// <summary>Prove complete membership of an authored scalar-reference group, independent of set order.</summary>
    private bool VerifyScalarReferenceSet(object collection, Type elementType, KsProcgenExtractedMapEntity source,
        EntityUid owner, string component, string prefix, bool allowEmpty)
    {
        var identity = (owner, component, prefix);
        if (_verifiedScalarSets.TryGetValue(identity, out var previous) &&
            ReferenceEquals(previous.Collection, collection) && previous.Element == elementType) return true;
        var expected = new HashSet<object?>();
        var elementPrefix = prefix + "/s:";
        var underlying = Nullable.GetUnderlyingType(elementType) ?? elementType;
        var found = false;
        foreach (var location in source.ReferenceLocations)
        {
            if (!work.Spend()) return false;
            if (location.ComponentType != component || !location.Path.StartsWith(elementPrefix, StringComparison.Ordinal)) continue;
            if (!work.Spend(amount: location.Path.Length)) return false;
            // Nested members need a separate whole-element correspondence proof; this adapter
            // handles only a scalar world reference at the set element itself.
            if (!int.TryParse(location.Path.AsSpan(elementPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var index) || index < 0) return false;
            if (!TryExpected(location, out var type, out var value) || type != underlying ||
                location.IsNull && Nullable.GetUnderlyingType(elementType) == null) return false;
            found = true;
            expected.Add(value);
        }
        if (!found && !allowEmpty) return false;
        var status = KsProcgenNativeCollectionStorage.VerifyScalarSet(collection, expected, work);
        if (status != KsProcgenCollectionReadStatus.Found)
        { _drift |= status == KsProcgenCollectionReadStatus.Missing; return false; }
        _verifiedScalarSets[identity] = (collection, elementType);
        return true;
    }
}
