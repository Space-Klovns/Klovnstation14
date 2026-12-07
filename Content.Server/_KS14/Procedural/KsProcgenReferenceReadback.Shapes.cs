using Content.Shared._KS14.Procedural;
using Robust.Shared.GameObjects;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenReferenceReadback
{
    internal bool TryVerifyShapes(KsProcgenExtractedMapEntity source, EntityUid owner, IComponentFactory factory,
        out KsProcgenIssue? issue)
    {
        issue = null;
        foreach (var shape in source.ReferenceShapes)
        {
            var location = new KsProcgenMapReferenceLocation(shape.ComponentType, KsProcgenMapReferenceKind.Entity, 0, shape.Path);
            if (!work.Spend() || shape.MetadataCharacters > int.MaxValue ||
                !work.Spend(amount: (int) shape.MetadataCharacters) ||
                !factory.TryGetRegistration(shape.ComponentType, out var registration)) return Reject(location, out issue);
            if (!entities.TryGetComponent(owner, registration.Type, out var component))
            { _drift = true; return Reject(location, out issue); }
            if (!TryRead(component, source, owner, location, out var value, out var type, out var setWitness) || setWitness || type == null)
                return Reject(location, out issue);
            // Flattened sole-include dictionaries share a source path with their wrapper. Traverse
            // only the already supported generated include chain, never an arbitrary property getter.
            if (TypeName(type) != shape.DeclaredType)
            {
                if (value == null || !KsProcgenIncludedDictionarySchema.TryResolve(value.GetType(), () => work.Spend(), 128,
                        out var includedPath, out _)) return Reject(location, out issue);
                foreach (var entry in includedPath)
                {
                    if (!work.Spend() || value == null || value.GetType() != entry.OwnerType ||
                        !KsProcgenNativeFieldSchema.TryStorage(entry.OwnerType, entry.Field, () => work.Spend(), out var storage))
                        return Reject(location, out issue);
                    value = storage!.GetValue(value); type = entry.Field.FieldType;
                    if (TypeName(type) == shape.DeclaredType) break;
                }
                if (TypeName(type) != shape.DeclaredType) return Reject(location, out issue);
            }
            if (shape.IsNull != (value == null)) { _drift = true; return Reject(location, out issue); }
            if (value == null) continue;
            if (!(Nullable.GetUnderlyingType(type) ?? type).IsInstanceOfType(value)) return Reject(location, out issue);
            if (shape.Kind == KsProcgenMapReferenceShapeKind.Object)
            {
                if (TypeName(value.GetType()) == shape.RuntimeType) continue;
                _drift = true; return Reject(location, out issue);
            }
            if (shape.Kind == KsProcgenMapReferenceShapeKind.Pair)
            {
                if (value.GetType() == (Nullable.GetUnderlyingType(type) ?? type) &&
                    KsProcgenNativePairSchema.TryTypes(value.GetType(), out _, out _) && shape.Count == 2) continue;
                return Reject(location, out issue);
            }
            int count;
            var status = value is Content.Server.NPC.NPCBlackboard blackboard && shape.Kind == KsProcgenMapReferenceShapeKind.Dictionary
                ? KsProcgenNativeCollectionStorage.BlackboardCount(blackboard, work, out count, ownerUid: owner)
                : KsProcgenNativeCollectionStorage.TryCount(value, shape.Kind, work, out count);
            if (status != KsProcgenCollectionReadStatus.Found)
            { _drift |= status == KsProcgenCollectionReadStatus.Missing; return Reject(location, out issue); }
            if (count == shape.Count) continue;
            _drift = true; return Reject(location, out issue);
        }
        return true;
    }

    private static string TypeName(Type type) => type.FullName ?? type.Name;
}
