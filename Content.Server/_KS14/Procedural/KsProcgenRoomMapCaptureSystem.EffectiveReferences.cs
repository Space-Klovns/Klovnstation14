using System.Globalization;
using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    private sealed record EffectiveReferences(IReadOnlyList<KsProcgenMapEntityReference> References,
        IReadOnlyList<KsProcgenMapReferenceLocation> Locations, IReadOnlyList<KsProcgenMapReferenceSet> Sets,
        IReadOnlyList<KsProcgenMapReferenceShape> Shapes, IReadOnlyList<string> Uninspected);

    private bool TryCaptureEffectiveReferences(SourceEntity entity, KsProcgenPrototypeManifest definitions,
        IReadOnlyDictionary<string, MappingDataNode> constructorDefaults, IReadOnlyList<string> constructorGaps, EntityWork work, CancellationToken cancellationToken, out EffectiveReferences effective, out KsProcgenIssue? issue)
    {
        effective = new([], [], [], [], []); issue = null;
        IReadOnlyDictionary<string, MappingDataNode> defaults = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
        if (entity.PrototypeId.Length != 0)
        {
            if (!work.EffectiveDefaults.TryGetValue(entity.PrototypeId, out defaults!))
            {
                if (!work.Spend()) return EntityBudget(out issue);
                var body = definitions.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == entity.PrototypeId);
                if (body == null) return Reject("UncapturedPrototypeReference", "Effective room slots require their captured prototype body.", out issue);
                if (body.CanonicalBody.Length > work.Limits.MaximumDefaultImageCharacters - work.DefaultImageCharacters)
                    return Reject("RoomEntityExtractionDefaultImageBudget", "Effective default image decoding exhausted its cumulative character allowance.", out issue);
                work.DefaultImageCharacters += body.CanonicalBody.Length;
                if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(body.CanonicalBody, definitions.Limits,
                        out var node, out var code, cancellationToken: cancellationToken) ||
                    node is not MappingDataNode root || !root.TryGet<ValueDataNode>("id", out var id) || id.Value != entity.PrototypeId ||
                    !root.TryGet<SequenceDataNode>("components", out var components))
                    return Reject(code ?? "RoomEntityEffectiveDefaultImage", "Effective reference inspection needs an identified captured component registry.", out issue);
                var decoded = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
                foreach (var item in components)
                {
                    if (!work.Spend()) return EntityBudget(out issue);
                    if (item is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var name) ||
                        !decoded.TryAdd(name.Value, KsProcgenTaggedMapping.WithoutType(component)))
                        return Reject("RoomEntityEffectiveDefaultImage", "Captured default component identities must be unique.", out issue);
                }
                defaults = decoded;
                work.EffectiveDefaults.Add(entity.PrototypeId, defaults);
            }
        }
        var combinedDefaults = defaults.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        foreach (var (name, fields) in constructorDefaults)
        {
            if (!work.Spend()) return EntityBudget(out issue);
            if (!combinedDefaults.TryAdd(name, fields))
                return Reject("RoomEntityConstructorIdentity", "Constructor images cannot replace captured prototype components.", out issue);
        }
        defaults = combinedDefaults;
        var authored = new Dictionary<string, MappingDataNode>(StringComparer.Ordinal);
        foreach (var component in entity.OverrideData)
        {
            if (!work.Spend()) return EntityBudget(out issue);
            authored.Add(component.Get<ValueDataNode>("type").Value, KsProcgenTaggedMapping.WithoutType(component));
        }
        var references = new List<KsProcgenMapEntityReference>();
        var locations = new List<KsProcgenMapReferenceLocation>();
        var sets = new List<KsProcgenMapReferenceSet>();
        var shapes = new List<KsProcgenMapReferenceShape>();
        var uninspected = new List<string>(entity.Uninspected.Concat(constructorGaps));
        var names = defaults.Keys.Concat(authored.Keys).Append("Transform").Distinct(StringComparer.Ordinal)
            .Except(entity.Removed, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal);
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Spend()) return EntityBudget(out issue);
            defaults.TryGetValue(name, out var parent);
            authored.TryGetValue(name, out var child);
            // Always a new root, including default-only images. Never mutate cached defaults or
            // raw override maps when installing the implicit copied transform-parent reference.
            // Preparation creates a Transform override even when none was authored. Other
            // default-only components retain their original root tag/null metadata.
            if (name == "Transform" && child == null) child = new();
            var image = child == null ? KsProcgenTaggedMapping.WithoutType(parent ?? new MappingDataNode()) :
                parent == null ? KsProcgenTaggedMapping.WithoutType(child) : KsProcgenTaggedMapping.OverlayPrepared(child, parent);
            if (name == "Transform") image["parent"] = new ValueDataNode(entity.Parent.ToString(CultureInfo.InvariantCulture));
            if (!Factory.TryGetRegistration(name, out var registration))
            { uninspected.Add(name); continue; }
            bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return work.Spend(); }
            // Defaults and raw overrides have their own native validation/capture receipts. This
            // read-only declaration traversal does not rerun arbitrary validators on cached nodes.
            var schema = new KsProcgenDeclaredReferenceSchema(_reflection, name, Spend, work.Limits.MaximumOverrideDepth);
            var described = false;
            if (constructorDefaults.ContainsKey(name))
            {
                var privateImage = (MappingDataNode) KsProcgenTaggedMapping.Clone(image, Spend, work.Limits.MaximumOverrideDepth);
                privateImage.Add("type", new ValueDataNode(name));
                var observed = new List<KsProcgenMapReferenceLocation>();
                var localEntities = new List<string>();
                var localTyped = new List<KsProcgenPrototypeReference>();
                var localResources = new List<KsProcgenResourceReference>();
                var localGaps = new List<string>();
                if (!TryInspectComponentReferences(entity.Uid, privateImage, new(), observed, new(), new(),
                        localEntities, localTyped, localResources, localGaps, work, cancellationToken, out issue)) return false;
                described = localGaps.Count == 0 && schema.TryInspect(registration.Type, image, observed);
                if (described)
                {
                    work.ConstructorEntityReferences.AddRange(localEntities);
                    work.ConstructorTypedReferences.AddRange(localTyped);
                    work.ConstructorResources.AddRange(localResources);
                }
            }
            else described = schema.TryDescribe(registration.Type, image);
            if (!described)
            {
                if (work.Used > work.Limits.MaximumGraphWork) return EntityBudget(out issue);
                uninspected.Add(name); continue;
            }
            foreach (var location in schema.ReferenceLocations)
            {
                if (!Spend()) return EntityBudget(out issue);
                if (location.Path.Length > work.Limits.MaximumReferencePathCharacters - work.ReferencePathCharacters)
                    return Reject("RoomEntityReferencePathBudget", "Effective reference paths exhausted their cumulative character allowance.", out issue);
                work.ReferencePathCharacters += location.Path.Length;
                locations.Add(location);
                if (location.TargetYamlUid > 0) references.Add(new(name, location.Kind, location.TargetYamlUid));
            }
            foreach (var set in schema.ReferenceSets)
            {
                if (!Spend()) return EntityBudget(out issue);
                if (set.Path.Length > work.Limits.MaximumReferencePathCharacters - work.ReferencePathCharacters)
                    return Reject("RoomEntityReferencePathBudget", "Effective reference set paths exhausted their cumulative character allowance.", out issue);
                work.ReferencePathCharacters += set.Path.Length;
                sets.Add(set);
            }
            foreach (var shape in schema.ReferenceShapes)
            {
                if (!Spend()) return EntityBudget(out issue);
                if (shape.MetadataCharacters > work.Limits.MaximumReferencePathCharacters - work.ReferencePathCharacters)
                    return Reject("RoomEntityReferencePathBudget", "Effective reference shape metadata exhausted its cumulative character allowance.", out issue);
                work.ReferencePathCharacters += (int) shape.MetadataCharacters;
                shapes.Add(shape);
            }
        }
        var authoredTargets = entity.References.ToHashSet();
        foreach (var reference in references)
        {
            if (!work.Spend()) return EntityBudget(out issue);
            if (authoredTargets.Contains(reference) || reference.ComponentType == "Transform" &&
                reference.Kind == KsProcgenMapReferenceKind.Entity && reference.TargetYamlUid == entity.Parent) continue;
            return Reject("RoomEntityUnexpectedDefaultReference", "A captured default introduced a positive world alias absent from the authored room graph.", out issue);
        }
        effective = new(references.AsReadOnly(), locations.AsReadOnly(), sets.AsReadOnly(), shapes.AsReadOnly(), uninspected.AsReadOnly());
        return true;
    }
}
