using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Validation;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenNodeValidationSystem
{
    /// <summary>Capture passive topology, detached leaf data and reference identity provenance.</summary>
    private static ValidationNode CheckResult(ValidationNode? result, DataNode source, Func<bool> spend, int maximumDepth)
    {
        var active = new HashSet<ValidationNode>(ReferenceEqualityComparer.Instance);
        var copies = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
        var leaves = new List<ResultLeafImage>();
        var leafBySource = new Dictionary<ValidationNode, ResultLeafImage>(ReferenceEqualityComparer.Instance);
        var errors = new List<ErrorNode>();
        string? failure = null;

        ValidationNode RejectResult()
        {
            var anchor = new ValueDataNode(string.Empty) { Start = source.Start, End = source.End };
            var error = new ErrorNode(anchor, $"{failure}: Scoped validation returned an unsupported or unbounded result graph.");
            return new KsProcgenValidationSnapshot(error, new() { error });
        }
        bool SpendNode(int depth)
        {
            if (!spend()) { failure = "ValidationResultWorkBudget"; return false; }
            if (depth > maximumDepth || maximumDepth is < 0 or > 128)
            { failure = "ValidationResultDepthBudget"; return false; }
            return true;
        }
        // Repeated DAG occurrences still contribute errors and bounded expanded work. Only
        // topology already copied into private containers is revisited here.
        bool SpendOwned(ValidationNode node, int depth, bool nodeSpent)
        {
            if (!nodeSpent && !SpendNode(depth)) return false;
            if (node is ErrorNode error) errors.Add(error);
            if (node is ValidatedMappingNode mapping)
            {
                foreach (var pair in mapping.Mapping)
                    if (!SpendOwned(pair.Key, depth + 1, nodeSpent: false) || !SpendOwned(pair.Value, depth + 1, nodeSpent: false)) return false;
            }
            else if (node is ValidatedSequenceNode sequence)
                foreach (var child in sequence.Sequence)
                    if (!SpendOwned(child, depth + 1, nodeSpent: false)) return false;
            return true;
        }
        ValidationNode? Copy(ValidationNode? node, int depth, KsProcgenValidationSnapshot? provenance = null)
        {
            if (!SpendNode(depth)) return null;
            if (node is null) { failure = "InvalidValidationResultNode"; return null; }
            if (copies.TryGetValue(node, out var known))
            {
                if (leafBySource.TryGetValue(node, out var previous) &&
                    (!ReferenceEquals(previous.Origin, provenance?.OriginalLeaf(node) ?? node) ||
                     !ReferenceEquals(previous.DataOrigin, provenance?.OriginalData(previous.Data) ?? previous.Data)))
                { failure = "UnsupportedValidationResultProvenance"; return null; }
                return SpendOwned(known, depth, nodeSpent: true) ? known : null;
            }
            if (node is KsProcgenValidationSnapshot snapshot)
            {
                var copied = Copy(snapshot.Tree, depth, provenance: snapshot);
                if (copied != null) copies.Add(node, copied);
                return copied;
            }
            if (CaptureResultLeaf(node, provenance) is { } leaf)
            {
                leaves.Add(leaf); leafBySource.Add(node, leaf);
                if (node is ErrorNode error) errors.Add(error);
                copies.Add(node, node); return node;
            }
            var type = node.GetType();
            if (type != typeof(ValidatedMappingNode) && type != typeof(ValidatedSequenceNode))
            { failure = "UnsupportedValidationResultNode (" + (type.FullName ?? type.Name) + ")"; return null; }
            if (!active.Add(node)) { failure = "ValidationResultCycle"; return null; }
            try
            {
                ValidationNode owned;
                if (node is ValidatedMappingNode mapping)
                {
                    if (mapping.Mapping == null) { failure = "InvalidValidationResultNode"; return null; }
                    var entries = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
                    foreach (var pair in mapping.Mapping)
                    {
                        var key = Copy(pair.Key, depth + 1, provenance: provenance);
                        if (key == null) return null;
                        var value = Copy(pair.Value, depth + 1, provenance: provenance);
                        if (value == null) return null;
                        if (!entries.TryAdd(key, value)) { failure = "InvalidValidationResultKey"; return null; }
                    }
                    owned = new ValidatedMappingNode(entries);
                }
                else
                {
                    var sequence = (ValidatedSequenceNode) node;
                    if (sequence.Sequence == null) { failure = "InvalidValidationResultNode"; return null; }
                    var entries = new List<ValidationNode>();
                    foreach (var child in sequence.Sequence)
                    {
                        var copied = Copy(child, depth + 1, provenance: provenance);
                        if (copied == null) return null;
                        entries.Add(copied);
                    }
                    owned = new ValidatedSequenceNode(entries);
                }
                copies.Add(node, owned); return owned;
            }
            finally { active.Remove(node); }
        }

        var tree = Copy(result, 0);
        if (tree == null) return RejectResult();
        // One bounded forest preserves data aliases between different validation leaves without
        // handing callback-owned nodes back through the returned tree or flat error list.
        var roots = new List<DataNode?>();
        foreach (var leaf in leaves) roots.Add(leaf.Data);
        if (!KsProcgenValidationInput.TryCaptureMany(roots, spend, maximumDepth, out var data, out var dataFailure))
        {
            failure = dataFailure switch
            {
                "ValidationInputWorkBudget" => "ValidationResultDataWorkBudget",
                "ValidationInputDepthBudget" => "ValidationResultDataDepthBudget",
                "ValidationInputCycle" => "ValidationResultDataCycle",
                "InvalidValidationInputMapping" => "InvalidValidationResultDataMapping",
                "UnsupportedValidationInputMappingOrder" => "UnsupportedValidationResultDataMappingOrder",
                "UnsupportedValidationInputNode" => "UnsupportedValidationResultDataNode",
                "UnsupportedValidationInputKey" => "UnsupportedValidationResultDataKey",
                _ => "InvalidValidationResultDataNode",
            };
            return RejectResult();
        }
        var replacements = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
        var dataOrigins = new Dictionary<DataNode, DataNode>(ReferenceEqualityComparer.Instance);
        var origins = new List<KsProcgenValidationOrigin>();
        for (var index = 0; index < leaves.Count; index++)
        {
            if (!SpendNode(0)) return RejectResult();
            var image = leaves[index]; var frozen = data!.Roots[index];
            var leaf = MaterializeResultLeaf(image, frozen);
            if (leaf == null) { failure = "UnsupportedValidationResultMetadata"; return RejectResult(); }
            if (dataOrigins.TryGetValue(frozen, out var previous) && !ReferenceEquals(previous, image.DataOrigin))
            { failure = "UnsupportedValidationResultProvenance"; return RejectResult(); }
            dataOrigins.TryAdd(frozen, image.DataOrigin);
            replacements.Add(image.Source, leaf);
            origins.Add(new(leaf, image.Origin, frozen, image.DataOrigin));
        }
        var rebuilt = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
        ValidationNode? ReplaceLeaves(ValidationNode node, int depth)
        {
            if (!SpendNode(depth)) return null;
            if (replacements.TryGetValue(node, out var leaf)) return leaf;
            if (rebuilt.TryGetValue(node, out var known)) return known;
            ValidationNode owned;
            if (node is ValidatedMappingNode mapping)
            {
                var entries = new Dictionary<ValidationNode, ValidationNode>(ReferenceEqualityComparer.Instance);
                foreach (var pair in mapping.Mapping)
                {
                    var key = ReplaceLeaves(pair.Key, depth + 1);
                    if (key == null) return null;
                    var value = ReplaceLeaves(pair.Value, depth + 1);
                    if (value == null) return null;
                    if (!entries.TryAdd(key, value)) { failure = "InvalidValidationResultKey"; return null; }
                }
                owned = new ValidatedMappingNode(entries);
            }
            else if (node is ValidatedSequenceNode sequence)
            {
                var entries = new List<ValidationNode>();
                foreach (var child in sequence.Sequence)
                {
                    var copied = ReplaceLeaves(child, depth + 1);
                    if (copied == null) return null;
                    entries.Add(copied);
                }
                owned = new ValidatedSequenceNode(entries);
            }
            else { failure = "InvalidValidationResultNode"; return null; }
            rebuilt.Add(node, owned); return owned;
        }
        tree = ReplaceLeaves(tree, 0);
        if (tree == null) return RejectResult();
        for (var index = 0; index < errors.Count; index++)
        {
            if (!SpendNode(0)) return RejectResult();
            if (!replacements.TryGetValue(errors[index], out var leaf) || leaf is not ErrorNode error)
            { failure = "InvalidValidationResultNode"; return RejectResult(); }
            errors[index] = error;
        }
        return new KsProcgenValidationSnapshot(tree, errors, origins: origins);
    }
}
