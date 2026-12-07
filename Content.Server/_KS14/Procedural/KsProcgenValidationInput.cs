using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>Private bounded validator input plus passive witnesses for its serialized content.</summary>
internal sealed class KsProcgenValidationInput
{
    private readonly List<NodeImage> _images;
    internal IReadOnlyList<DataNode> Roots { get; }
    internal DataNode Root => Roots[0];

    private KsProcgenValidationInput(List<DataNode> roots, List<NodeImage> images)
    { Roots = Array.AsReadOnly(roots.ToArray()); _images = images; }

    private sealed record NodeImage(DataNode Node, string? Tag, bool IsNull, string? Value,
        DataNode[] Children, string[] Keys, string?[] KeyTags, string[] LookupKeys);

    internal static bool TryCapture(DataNode? source, Func<bool> spend, int maximumDepth,
        out KsProcgenValidationInput? input, out string? issue)
        => TryCaptureMany(new[] { source }, spend, maximumDepth, out input, out issue);

    internal static bool TryCaptureMany(IReadOnlyList<DataNode?> sources, Func<bool> spend, int maximumDepth,
        out KsProcgenValidationInput? input, out string? issue)
    {
        input = null; issue = null;
        if (maximumDepth is < 0 or > 128) { issue = "ValidationInputDepthBudget"; return false; }
        string? failure = null;
        var images = new List<NodeImage>();
        var active = new HashSet<DataNode>(ReferenceEqualityComparer.Instance);
        var copies = new Dictionary<DataNode, DataNode>(ReferenceEqualityComparer.Instance);
        bool Spend(int depth)
        {
            if (maximumDepth is < 0 or > 128 || depth > maximumDepth)
            { failure = "ValidationInputDepthBudget"; return false; }
            if (spend()) return true;
            failure = "ValidationInputWorkBudget"; return false;
        }
        // Shared DAG occurrences still cost traversal work, but retain their native node identity.
        bool ChargeOwned(DataNode node, int depth, bool nodeSpent)
        {
            if (!nodeSpent && !Spend(depth)) return false;
            if (node is SequenceDataNode sequence)
            {
                foreach (var child in sequence)
                    if (!ChargeOwned(child, depth + 1, nodeSpent: false)) return false;
            }
            else if (node is MappingDataNode mapping)
                foreach (var pair in mapping.Children)
                    if (!Spend(depth) || !ChargeOwned(pair.Value, depth + 1, nodeSpent: false)) return false;
            return true;
        }
        DataNode? Copy(DataNode? node, int depth)
        {
            if (!Spend(depth)) return null;
            if (node is null) { failure = "InvalidValidationInputNode"; return null; }
            if (active.Contains(node)) { failure = "ValidationInputCycle"; return null; }
            if (copies.TryGetValue(node, out var known)) return ChargeOwned(known, depth, nodeSpent: true) ? known : null;
            if (!active.Add(node)) { failure = "ValidationInputCycle"; return null; }
            try
            {
                DataNode owned;
                var children = new List<DataNode>();
                var keys = new List<string>();
                var tags = new List<string?>();
                var lookupKeys = new List<string>();
                switch (node)
                {
                    case ValueDataNode scalar:
                        owned = new ValueDataNode(scalar.Value) { Tag = scalar.Tag, IsNull = scalar.IsNull };
                        break;
                    case SequenceDataNode sequence:
                        var copiedSequence = new SequenceDataNode { Tag = sequence.Tag, IsNull = sequence.IsNull };
                        foreach (var child in sequence)
                        {
                            var copy = Copy(child, depth + 1);
                            if (copy == null) return null;
                            copiedSequence.Add(copy); children.Add(copy);
                        }
                        owned = copiedSequence;
                        break;
                    case MappingDataNode mapping:
                        var entries = new List<(string Key, string? Tag, DataNode Value)>();
                        var names = new HashSet<string>(StringComparer.Ordinal);
                        var byName = new Dictionary<string, (string? Tag, DataNode Value)>(StringComparer.Ordinal);
                        if (mapping.Children.Count != mapping.Count)
                        { failure = "InvalidValidationInputMapping"; return null; }
                        foreach (var (key, value) in mapping)
                        {
                            if (!Spend(depth)) return null;
                            if (!names.Add(key) || !mapping.Children.TryGetValue(key, out var stored) || !ReferenceEquals(value, stored))
                            { failure = "InvalidValidationInputMapping"; return null; }
                            var keyNode = mapping.GetKeyNode(key);
                            // Public key metadata must describe the actual string key. Opaque
                            // event-parser tags remain a separate native declaration limitation.
                            if (keyNode.IsNull || keyNode.Value != key)
                            { failure = "UnsupportedValidationInputKey"; return null; }
                            var copy = Copy(value, depth + 1);
                            if (copy == null) return null;
                            entries.Add((key, keyNode.Tag, copy)); byName.Add(key, (keyNode.Tag, copy));
                            keys.Add(key); tags.Add(keyNode.Tag); children.Add(copy);
                        }
                        if (entries.Count != mapping.Children.Count)
                        { failure = "InvalidValidationInputMapping"; return null; }
                        var differentOrder = false;
                        foreach (var key in mapping.Children.Keys)
                        {
                            if (!Spend(depth)) return null;
                            if (lookupKeys.Count >= keys.Count || !names.Contains(key))
                            { failure = "InvalidValidationInputMapping"; return null; }
                            differentOrder |= key != keys[lookupKeys.Count];
                            lookupKeys.Add(key);
                        }
                        if (lookupKeys.Count != keys.Count) { failure = "InvalidValidationInputMapping"; return null; }
                        if (!differentOrder)
                            owned = KsProcgenTaggedMapping.Create(entries, mapping.Tag, mapping.IsNull, retainKeyNodes: true);
                        else
                        {
                            // Public Remove/InsertAt can leave lookup and serialized order distinct.
                            // Preserve both views through those same APIs; bound the possible native
                            // list scanning/shifting before each move, then verify the lookup view.
                            var lookupEntries = new List<(string Key, string? Tag, DataNode Value)>();
                            foreach (var key in lookupKeys)
                            {
                                if (!Spend(depth)) return null;
                                lookupEntries.Add((key, byName[key].Tag, byName[key].Value));
                            }
                            var reordered = KsProcgenTaggedMapping.Create(lookupEntries, mapping.Tag, mapping.IsNull, retainKeyNodes: true);
                            for (var index = 0; index < entries.Count; index++)
                            {
                                if (!Spend(depth)) return null;
                                var entry = entries[index];
                                if (reordered[index].Key == entry.Key) continue;
                                for (var probe = 0L; probe < 3L * entries.Count; probe++)
                                    if (!Spend(depth)) return null;
                                if (!reordered.Remove(entry.Key)) { failure = "InvalidValidationInputMapping"; return null; }
                                reordered.InsertAt(index, entry.Key, entry.Value);
                            }
                            var position = 0;
                            foreach (var key in reordered.Children.Keys)
                            {
                                if (!Spend(depth)) return null;
                                if (position >= lookupKeys.Count || key != lookupKeys[position++] ||
                                    reordered.GetKeyNode(key).Tag != byName[key].Tag)
                                { failure = "UnsupportedValidationInputMappingOrder"; return null; }
                            }
                            if (position != lookupKeys.Count) { failure = "InvalidValidationInputMapping"; return null; }
                            owned = reordered;
                        }
                        break;
                    default:
                        failure = "UnsupportedValidationInputNode"; return null;
                }
                owned.Start = node.Start; owned.End = node.End;
                images.Add(new(owned, owned.Tag, owned.IsNull, (owned as ValueDataNode)?.Value,
                    children.ToArray(), keys.ToArray(), tags.ToArray(), lookupKeys.ToArray()));
                copies.Add(node, owned);
                return owned;
            }
            finally { active.Remove(node); }
        }
        var roots = new List<DataNode>();
        foreach (var source in sources)
        {
            var captured = Copy(source, 0);
            if (captured == null) { issue = failure; return false; }
            roots.Add(captured);
        }
        input = new(roots, images); return true;
    }

    internal string? CheckUnchanged(Func<bool> spend)
    {
        foreach (var image in _images)
        {
            if (!spend()) return "ValidationInputWorkBudget";
            var node = image.Node;
            // Only the exact sealed native nodes captured above are inspected. Do not traverse
            // a newly inserted unknown node, invoke virtual copying/equality, or enumerate output.
            if (node.Tag != image.Tag || node.IsNull != image.IsNull) return "ValidationInputChanged";
            if (node is ValueDataNode scalar)
            {
                if (scalar.Value != image.Value) return "ValidationInputChanged";
            }
            else if (node is SequenceDataNode sequence)
            {
                if (sequence.Count != image.Children.Length) return "ValidationInputChanged";
                for (var index = 0; index < image.Children.Length; index++)
                {
                    if (!spend()) return "ValidationInputWorkBudget";
                    if (!ReferenceEquals(sequence[index], image.Children[index])) return "ValidationInputChanged";
                }
            }
            else
            {
                var mapping = (MappingDataNode) node;
                if (mapping.Count != image.Keys.Length || mapping.Children.Count != image.Keys.Length) return "ValidationInputChanged";
                var index = 0;
                foreach (var (key, value) in mapping)
                {
                    if (!spend()) return "ValidationInputWorkBudget";
                    if (index >= image.Keys.Length || key != image.Keys[index] || !ReferenceEquals(value, image.Children[index]) ||
                        !mapping.Children.TryGetValue(key, out var stored) || !ReferenceEquals(value, stored)) return "ValidationInputChanged";
                    var keyNode = mapping.GetKeyNode(key);
                    if (keyNode.Tag != image.KeyTags[index] || keyNode.IsNull || keyNode.Value != key) return "ValidationInputChanged";
                    index++;
                }
                if (index != image.Keys.Length) return "ValidationInputChanged";
                // Native mapping enumeration uses its ordered list; Children exposes a second
                // dictionary view. A remove/reinsert can reorder either one independently.
                index = 0;
                foreach (var key in mapping.Children.Keys)
                {
                    if (!spend()) return "ValidationInputWorkBudget";
                    if (index >= image.LookupKeys.Length || key != image.LookupKeys[index++]) return "ValidationInputChanged";
                }
                if (index != image.LookupKeys.Length) return "ValidationInputChanged";
            }
        }
        return null;
    }
}
