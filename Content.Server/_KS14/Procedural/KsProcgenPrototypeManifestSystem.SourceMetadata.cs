using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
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
        CancellationToken cancellationToken, out KsProcgenSourceMetadataInputs inputs)
    {
        var catalog = SourceCategoryCatalog(work, context, cancellationToken);
        // Native prototype construction supplies components even when the declaration omits them.
        var defaults = ReadCapturedInput<EntityPrototype>(new MappingDataNode
            { { "id", new ValueDataNode(request.PrototypeId) } }, context, work, skipHook: true);
        var intrinsicComponents = defaults.Components.Keys.ToArray();
        var owned = request.AuthoredSet == null ? null : ResolveAuthoredSet(request.AuthoredSet, work, cancellationToken);
        var memo = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var componentRules = new SortedDictionary<string, DataNode>(StringComparer.Ordinal);
        var parentInputs = new SortedDictionary<string, DataNode>(StringComparer.Ordinal);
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
        var rules = new MappingDataNode
        {
            { "intrinsicComponents", new SequenceDataNode(intrinsicComponents.OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => (DataNode) new ValueDataNode(name)).ToArray()) },
            { "componentRules", new MappingDataNode(componentRules.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)) },
            { "parentDeclarations", new MappingDataNode(parentInputs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)) },
        };
        var ruleText = new StringBuilder();
        if (!work.Write(rules, ruleText, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        inputs = new(work.SourceCategoryCanonical!, ruleText.ToString());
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
                        if (Factory.IsIgnored(name))
                        {
                            componentRules.TryAdd(name, new MappingDataNode { { "ignored", new ValueDataNode("true") } });
                            continue;
                        }
                        throw new KsProcgenCapturedPrototypeException("UnknownSourceMetadataComponent");
                    }
                    var attribute = registration.Type.GetCustomAttribute<EntityCategoryAttribute>();
                    if (!componentRules.ContainsKey(name))
                    {
                        var attributes = new SequenceDataNode();
                        foreach (var category in attribute?.Categories ?? [])
                        { Spend(); attributes.Add(new ValueDataNode(category)); }
                        componentRules.Add(name, new MappingDataNode
                        {
                            { "ignored", new ValueDataNode("false") },
                            { "runtimeType", new ValueDataNode(registration.Type.FullName ?? registration.Type.Name) },
                            { "networked", new ValueDataNode(registration.Networked ? "true" : "false") },
                            { "categories", attributes },
                        });
                    }
                    foreach (var category in catalog.Values)
                    {
                        Spend();
                        if (category.Components?.Contains(name) == true) Add(category.ID);
                    }
                    if (attribute != null)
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
            if (text == null) throw new KsProcgenCapturedPrototypeException("UncapturedSourceMetadataParent");
            work.SpendAuthoredInput(text.Length);
            if (!TryDecodeCanonicalBody(text, work.Limits, out var node, out _, cancellationToken: cancellationToken) || node is not MappingDataNode mapping)
                throw new KsProcgenCapturedPrototypeException("UncapturedSourceMetadataParent");
            if (!work.Write(mapping, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            parentInputs.TryAdd(id, new ValueDataNode(text));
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
        var images = new SequenceDataNode();
        foreach (var category in values.OrderBy(category => category.ID, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (category.Components?.Count > work.Limits.MaximumComponentsPerEntity)
                throw new KsProcgenCapturedPrototypeException("PrototypeManifestComponentBudget");
            var node = WriteCapturedData(typeof(EntityCategoryPrototype), category, context, work.Limits);
            var image = new StringBuilder();
            if (!work.Write(node, image, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            // Keep the inference catalog tied to both the original native image and the
            // actual detached value used below, not just to bytes captured before reading.
            var expected = image.ToString();
            images.Add(new ValueDataNode(expected));
            var copy = ReadCapturedInput<EntityCategoryPrototype>(node, context, work, skipHook: true);
            var reproduced = new StringBuilder();
            if (!work.Write(WriteCapturedData(typeof(EntityCategoryPrototype), copy, context, work.Limits), reproduced, 0))
                throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            if (copy.ID != category.ID || !StringComparer.Ordinal.Equals(expected, reproduced.ToString()))
                throw new KsProcgenCapturedPrototypeException("ResolvedPrototypeCategoryReadbackDrift");
            result.Add(copy.ID, copy);
        }
        var canonical = new StringBuilder();
        if (!work.Write(images, canonical, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        work.SourceCategoryCanonical = canonical.ToString();
        work.SourceCategoryDefinitions = result;
        return result;
    }

    /// <summary>Reobserve the entire catalog after native readers, including categories with no selected members.</summary>
    private bool CheckSourceMetadataCatalogs(IEnumerable<KsProcgenResolvedPrototypeSource> sources, CaptureWork work,
        CancellationToken cancellationToken, out KsProcgenIssue? issue)
    {
        issue = null;
        var expected = sources.Select(source => source.MetadataInputs?.CanonicalCategoryCatalog).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToArray();
        if (expected.Length == 0) return true;
        work.SourceCategoryDefinitions = null;
        work.SourceCategoryCanonical = null;
        var context = new PrototypeContext(_serializationManager, captureTraversalWork: work.SpendCaptureTraversal,
            cancellationToken: cancellationToken);
        SourceCategoryCatalog(work, context, cancellationToken);
        if (expected.All(catalog => catalog == work.SourceCategoryCanonical)) return true;
        issue = new("ResolvedPrototypeSourceMetadataInputsDrift", "The category inference catalog changed during source processing.");
        return false;
    }
}
