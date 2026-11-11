using System.Linq;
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
    private sealed record AuthoredRow(Type Type, MappingDataNode Node, IReadOnlyList<string> Parents);

    private Dictionary<(string Kind, string Id), string> ResolveAuthoredSet(KsProcgenAuthoredPrototypeSet set,
        CaptureWork work, CancellationToken cancellationToken)
    {
        if (work.AuthoredSets.TryGetValue(set, out var cached)) return cached;
        if (set.DocumentCount > work.Limits.MaximumDefinitions || set.Declarations.Count > work.Limits.MaximumDefinitions)
            throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
        if (set.SourceReferenceCount > work.Limits.MaximumReferences - work.AuthoredReferences)
            throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
        work.AuthoredReferences += set.SourceReferenceCount;
        var rows = new Dictionary<(string Kind, string Id), AuthoredRow>();
        foreach (var source in set.Declarations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ProtoMan.TryGetKindType(source.Kind, out var type))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
            var root = MaterializeAuthoredDocument(source.Source, work, cancellationToken, declarationIndex: source.DeclarationIndex);
            if (root.Tag != null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
            Charge(root);
            // Native loading resolves the kind before expanding variants; it cannot itself
            // be selected by a CreateVariants mapping. The explicit owned kind must stay fixed.
            if (root.Has("type") && (!root.TryGet<ValueDataNode>("type", out var originalKind) || originalKind.Value != source.Kind))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeKind");
            root = ProjectAuthoredVariant(root, source.Source, source.PrototypeId, source.VariantIndex, work, cancellationToken,
                declarationIndex: source.DeclarationIndex);
            RejectPartialDirectives(root, cancellationToken);
            if (root.Has("type") && (!root.TryGet<ValueDataNode>("type", out var baseKind) || baseKind.Value != source.Kind))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeKind");
            root = ApplyAuthoredOverlays(source, root, work, cancellationToken);
            RejectPartialDirectives(root, cancellationToken);
            if (root.Has("type"))
            {
                if (!root.TryGet<ValueDataNode>("type", out var kind) || kind.Value != source.Kind)
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeKind");
                root = KsProcgenTaggedMapping.WithoutType(root);
            }
            var parents = new List<string>();
            if (root.Has("parent"))
            {
                if (!typeof(IInheritingPrototype).IsAssignableFrom(type))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredPrototypeParents");
                var parent = root["parent"];
                IEnumerable<DataNode> values = parent is SequenceDataNode list ? list : new[] { parent };
                foreach (var value in values)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (++work.AuthoredReferences > work.Limits.MaximumReferences)
                        throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeReferenceBudget");
                    if (value is not ValueDataNode name || name.IsNull || !SourceId(name.Value))
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeParent");
                    parents.Add(name.Value);
                }
            }
            if (root.Has("abstract") && (!root.TryGet<ValueDataNode>("abstract", out var flag) || flag.IsNull || !bool.TryParse(flag.Value, out _)))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeAbstractFlag");
            rows.Add((source.Kind, source.PrototypeId), new(type, root, parents.AsReadOnly()));
        }
        var resolved = new Dictionary<(string Kind, string Id), string>();
        var heights = new Dictionary<(string Kind, string Id), int>();
        var active = new HashSet<(string Kind, string Id)>();
        foreach (var key in rows.Keys.OrderBy(key => key.Kind, StringComparer.Ordinal).ThenBy(key => key.Id, StringComparer.Ordinal))
            Resolve(key, 0);
        work.AuthoredSets.Add(set, resolved);
        return resolved;

        string Resolve((string Kind, string Id) key, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > work.MaximumDepth) throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeParentDepthBudget");
            if (resolved.TryGetValue(key, out var done)) return done;
            if (!active.Add(key)) throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeParentCycle");
            if (!rows.TryGetValue(key, out var row)) throw new KsProcgenCapturedPrototypeException("MissingAuthoredPrototypeParent");
            var current = row.Node;
            var height = 0;
            foreach (var parentId in row.Parents)
            {
                var parentKey = (key.Kind, parentId);
                var parentText = Resolve(parentKey, depth + 1);
                height = Math.Max(height, heights[parentKey] + 1);
                if (height > work.MaximumDepth) throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeParentDepthBudget");
                // Each inheritance edge gets a fresh parent image; custom handlers cannot poison
                // cached parent nodes subsequently used by a sibling declaration.
                work.SpendAuthoredInput(parentText.Length);
                if (!TryDecodeCanonicalBody(parentText, work.Limits, out var parent, out var code, cancellationToken: cancellationToken))
                    throw new KsProcgenCapturedPrototypeException(code!);
                Charge(parent!);
                var composed = _serializationManager.PushComposition(row.Type, parent!, current, context: new PrototypeContext(_serializationManager, cancellationToken: cancellationToken));
                if (composed is not MappingDataNode mapping || ReferenceEquals(composed, current) || ReferenceEquals(composed, parent))
                    throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredCompositionShape");
                current = mapping;
                Charge(current);
            }
            var text = new StringBuilder();
            if (!work.Write(current, text, 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            var canonical = text.ToString();
            resolved.Add(key, canonical); heights.Add(key, height); active.Remove(key);
            return canonical;
        }

        void Charge(DataNode node)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!work.Write(node, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        }
    }

    private static void RejectPartialDirectives(DataNode node, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        static bool Partial(string? tag) => tag != null && (tag.Equals("!Remove", StringComparison.OrdinalIgnoreCase) ||
            tag.Equals("!Clear", StringComparison.OrdinalIgnoreCase) || tag.Equals("!PartialOnly", StringComparison.OrdinalIgnoreCase) ||
            tag.Equals("!PartialModified", StringComparison.OrdinalIgnoreCase) || tag.StartsWith("!Index:", StringComparison.OrdinalIgnoreCase) ||
            tag.StartsWith("!CombineIndex:", StringComparison.OrdinalIgnoreCase));
        if (Partial(node.Tag)) throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredPartialDirective");
        if (node is MappingDataNode mapping)
            foreach (var (key, child) in mapping.Children)
            {
                if (Partial(mapping.GetKeyNode(key).Tag)) throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredPartialDirective");
                RejectPartialDirectives(child, cancellationToken);
            }
        else if (node is SequenceDataNode sequence)
            foreach (var child in sequence) RejectPartialDirectives(child, cancellationToken);
    }
}
