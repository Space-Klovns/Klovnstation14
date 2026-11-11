using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    /// <summary>
    /// Independently reconcile raw overrides before pose rewriting, then effective default/override
    /// images before loading. Each has its own captured slots, sets and shapes. No live component
    /// is read or decoded here. Generated metadata can construct defaults; R17 isolation applies.
    /// </summary>
    private bool TryValidateOverrideReferences(KsProcgenExtractedMapEntity source,
        IReadOnlyDictionary<string, MappingDataNode> overrides, KsProcgenReferenceReadbackWork work,
        int maximumDepth, CancellationToken cancellationToken, out KsProcgenIssue? issue, bool effectiveImages = false)
    {
        issue = null;
        bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return work.Spend(); }
        if (!source.HasEffectiveReferenceContract || source.OverrideReferenceContract == null)
            return Reject("RoomInstantiationEffectiveReferenceContractRequired", "Native copying requires separate raw-override and effective-image reference contracts.", out issue);
        var declaredLocations = effectiveImages ? source.ReferenceLocations : source.OverrideReferenceContract.Locations;
        var declaredSets = effectiveImages ? source.ReferenceSets : source.OverrideReferenceContract.Sets;
        var declaredShapes = effectiveImages ? source.ReferenceShapes : source.OverrideReferenceContract.Shapes;
        var locations = new Dictionary<string, List<KsProcgenMapReferenceLocation>>(StringComparer.Ordinal);
        var shapes = new Dictionary<string, HashSet<KsProcgenMapReferenceShape>>(StringComparer.Ordinal);
        foreach (var shape in declaredShapes)
        {
            if (!Spend() || shape.MetadataCharacters > int.MaxValue || !work.Spend(amount: (int) shape.MetadataCharacters))
                return SourceGraphBudget(out issue);
            if (!overrides.ContainsKey(shape.ComponentType)) return OverrideReferenceMismatch(out issue);
            if (!shapes.TryGetValue(shape.ComponentType, out var group)) shapes.Add(shape.ComponentType, group = new());
            if (!group.Add(shape)) return OverrideReferenceMismatch(out issue);
        }
        var sets = new Dictionary<string, HashSet<KsProcgenMapReferenceSet>>(StringComparer.Ordinal);
        foreach (var set in declaredSets)
        {
            if (!Spend() || !work.Spend(amount: set.Path.Length)) return SourceGraphBudget(out issue);
            if (!overrides.ContainsKey(set.ComponentType)) return OverrideReferenceMismatch(out issue);
            if (!sets.TryGetValue(set.ComponentType, out var group)) sets.Add(set.ComponentType, group = new());
            if (!group.Add(set)) return OverrideReferenceMismatch(out issue);
        }
        foreach (var location in declaredLocations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Spend() || !work.Spend(location.Path.Length)) return SourceGraphBudget(out issue);
            if (!overrides.ContainsKey(location.ComponentType))
                return OverrideReferenceMismatch(out issue);
            if (!locations.TryGetValue(location.ComponentType, out var componentLocations))
                locations.Add(location.ComponentType, componentLocations = new());
            componentLocations.Add(location);
        }
        foreach (var (name, image) in overrides)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Spend()) return SourceGraphBudget(out issue);
            var observed = locations.GetValueOrDefault(name);
            if (!Factory.TryGetRegistration(name, out var registration))
            {
                if (Factory.IsIgnored(name) && observed == null && !sets.ContainsKey(name) && !shapes.ContainsKey(name)) continue;
                return OverrideReferenceMismatch(out issue);
            }
            // The same independent declaration walker used during extraction now sees the
            // exact decoded image that this preparation will load, rather than trusting a label.
            var schema = new KsProcgenDeclaredReferenceSchema(_reflection, name, Spend, maximumDepth);
            if (schema.TryInspect(registration.Type, image, observed ?? []) &&
                (sets.GetValueOrDefault(name) ?? new HashSet<KsProcgenMapReferenceSet>()).SetEquals(schema.ReferenceSets) &&
                (shapes.GetValueOrDefault(name) ?? new HashSet<KsProcgenMapReferenceShape>()).SetEquals(schema.ReferenceShapes)) continue;
            if (work.Exhausted) return SourceGraphBudget(out issue);
            return OverrideReferenceMismatch(out issue);
        }
        return true;
    }

    private static bool OverrideReferenceMismatch(out KsProcgenIssue? issue) =>
        Reject("RoomInstantiationReferenceImageMismatch",
            "Captured reference locations, set contracts and shape contracts must exactly match the component images being prepared.", out issue);
}
