using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>Reconstruct effective metadata as detached data, never through private prototype setters.</summary>
    private string BuildSourceMetadata(KsProcgenResolvedPrototypeSourceRequest request, EntityPrototype parsed,
        MappingDataNode root, KsProcgenPrototypeManifest native, CaptureWork work, PrototypeContext context,
        CancellationToken cancellationToken)
    {
        var catalog = SourceCategoryCatalog(work, context, cancellationToken);
        // Native prototype construction supplies components even when the declaration omits them.
        var defaults = _serializationManager.Read<EntityPrototype>(new MappingDataNode
            { { "id", new ValueDataNode(request.PrototypeId) } }, context: context, skipHook: true, notNullableOverride: true);
        var intrinsicComponents = defaults.Components.Keys.ToArray();
        var owned = request.AuthoredSet == null ? null : ResolveAuthoredSet(request.AuthoredSet, work, cancellationToken);
        var memo = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var categories = Categories(request.PrototypeId, root, 0);
        var categoryNodes = new SequenceDataNode();
        foreach (var id in categories.OrderBy(id => id, StringComparer.Ordinal))
            categoryNodes.Add(WriteCapturedData(typeof(EntityCategoryPrototype), catalog[id], context, work.Limits));
        var network = new MappingDataNode();
        foreach (var (name, entry) in parsed.Components.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            network.Add(name, new ValueDataNode(entry.Component.NetSyncEnabled ? "true" : "false"));
        var metadata = new MappingDataNode
        {
            { "hideSpawnMenu", new ValueDataNode(categories.Any(id => catalog[id].HideSpawnMenu) ? "true" : "false") },
            { "categories", categoryNodes },
            { "componentNetSync", network },
        };
        var text = new StringBuilder();
        if (!work.Write(metadata, text, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        return text.ToString();

        HashSet<string> Categories(string id, MappingDataNode? supplied, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > work.MaximumDepth) throw new KsProcgenCapturedPrototypeException("SourceMetadataParentDepthBudget");
            if (supplied == null && memo.TryGetValue(id, out var result)) return result;
            if (!active.Add(id)) throw new KsProcgenCapturedPrototypeException("SourceMetadataParentCycle");
            var node = supplied ?? ParentNode(id);
            if (!node.TryGet<ValueDataNode>("id", out var identifier) || identifier.Value != id)
                throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataParent");
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (node.TryGet("categories", out var explicitNode) && !explicitNode.IsNull)
            {
                if (explicitNode is not SequenceDataNode explicitCategories)
                    throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataCategories");
                foreach (var value in explicitCategories)
                {
                    Spend();
                    if (value is not ValueDataNode category || category.IsNull) throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataCategory");
                    Add(category.Value);
                }
            }
            if (node.TryGet("parent", out var parentNode) && !parentNode.IsNull)
            {
                IEnumerable<DataNode> parents = parentNode is SequenceDataNode list ? list : new[] { parentNode };
                foreach (var value in parents)
                {
                    Spend();
                    if (++work.AuthoredReferences > work.Limits.MaximumReferences) throw new KsProcgenCapturedPrototypeException("SourceMetadataParentReferenceBudget");
                    if (value is not ValueDataNode parent || parent.IsNull || !SourceId(parent.Value))
                        throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataParent");
                    foreach (var category in Categories(parent.Value, null, depth + 1))
                        if (catalog[category].Inheritable) Add(category);
                }
            }
            var abstractPrototype = false;
            if (node.TryGet("abstract", out var abstractNode))
            {
                if (abstractNode is not ValueDataNode flag || flag.IsNull || !bool.TryParse(flag.Value, out abstractPrototype))
                    throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataAbstractFlag");
            }
            // Abstract templates contribute explicit/inherited categories, but not component inference.
            if (!abstractPrototype)
            {
                var names = new HashSet<string>(supplied != null ? parsed.Components.Keys : intrinsicComponents, StringComparer.Ordinal);
                if (supplied == null && node.TryGet<SequenceDataNode>("components", out var components))
                    foreach (var value in components)
                    {
                        Spend();
                        if (value is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var name))
                            throw new KsProcgenCapturedPrototypeException("InvalidSourceMetadataComponents");
                        names.Add(name.Value);
                    }
                if (names.Count > work.Limits.MaximumComponentsPerEntity)
                    throw new KsProcgenCapturedPrototypeException("PrototypeManifestComponentBudget");
                foreach (var name in names.OrderBy(name => name, StringComparer.Ordinal))
                {
                    Spend();
                    if (!Factory.TryGetRegistration(name, out var registration))
                    {
                        if (Factory.IsIgnored(name)) continue;
                        throw new KsProcgenCapturedPrototypeException("UnknownSourceMetadataComponent");
                    }
                    foreach (var category in catalog.Values)
                    {
                        Spend();
                        if (category.Components?.Contains(name) == true) Add(category.ID);
                    }
                    if (registration.Type.GetCustomAttribute<EntityCategoryAttribute>() is { } attribute)
                        foreach (var category in attribute.Categories) { Spend(); Add(category); }
                }
            }
            active.Remove(id);
            if (supplied == null) memo.Add(id, set);
            return set;

            void Add(string category)
            {
                if (!catalog.ContainsKey(category)) throw new KsProcgenCapturedPrototypeException("MissingSourceMetadataCategory");
                set.Add(category);
                if (set.Count > work.Limits.MaximumCategoriesPerEntity) throw new KsProcgenCapturedPrototypeException("PrototypeManifestCategoryBudget");
            }
        }

        MappingDataNode ParentNode(string id)
        {
            string? text;
            if (owned != null) owned.TryGetValue((request.Kind, id), out text);
            else text = native.Bodies.FirstOrDefault(body => body.PrototypeId == id &&
                body.Kind is KsProcgenPrototypeBodyKind.Entity or KsProcgenPrototypeBodyKind.EntityDeclaration)?.CanonicalDeclaration;
            if (text == null || !TryDecodeCanonicalBody(text, work.Limits, out var node, out _) || node is not MappingDataNode mapping)
                throw new KsProcgenCapturedPrototypeException("UncapturedSourceMetadataParent");
            if (!work.Write(mapping, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            return mapping;
        }

        void Spend()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        }
    }

    private Dictionary<string, EntityCategoryPrototype> SourceCategoryCatalog(CaptureWork work, PrototypeContext context,
        CancellationToken cancellationToken)
    {
        if (work.SourceCategoryDefinitions != null) return work.SourceCategoryDefinitions;
        var values = new List<EntityCategoryPrototype>();
        foreach (var category in ProtoMan.EnumeratePrototypes<EntityCategoryPrototype>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (values.Count >= work.Limits.MaximumDefinitions) throw new KsProcgenCapturedPrototypeException("SourceMetadataCategoryCatalogBudget");
            values.Add(category);
        }
        var result = new Dictionary<string, EntityCategoryPrototype>(StringComparer.Ordinal);
        foreach (var category in values.OrderBy(category => category.ID, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (category.Components?.Count > work.Limits.MaximumComponentsPerEntity)
                throw new KsProcgenCapturedPrototypeException("PrototypeManifestComponentBudget");
            var node = WriteCapturedData(typeof(EntityCategoryPrototype), category, context, work.Limits);
            if (!work.Write(node, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            var copy = _serializationManager.Read<EntityCategoryPrototype>(node, context: context, skipHook: true, notNullableOverride: true);
            result.Add(copy.ID, copy);
        }
        work.SourceCategoryDefinitions = result;
        return result;
    }
}
