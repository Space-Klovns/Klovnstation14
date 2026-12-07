using System.Linq;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Content.Server._KS14.Procedural;

/// <summary>
/// Constructs detached mapping-key metadata through the existing public YAML representation API.
/// Callers must supply entries from a representation-model mapping or their own captured image;
/// upstream event-parser key tags are not exposed by GetKeyNode and must not be guessed here.
/// </summary>
internal static class KsProcgenTaggedMapping
{
    internal static MappingDataNode Create(IReadOnlyList<(string Key, string? Tag, DataNode Value)> entries,
        string? tag, bool isNull, bool retainKeyNodes = false)
    {
        MappingDataNode result;
        if (retainKeyNodes || entries.Any(entry => entry.Tag != null))
        {
            var representation = new YamlMappingNode();
            foreach (var entry in entries)
            {
                var key = new YamlScalarNode(entry.Key) { Style = ScalarStyle.DoubleQuoted };
                if (entry.Tag != null) key.Tag = entry.Tag;
                representation.Add(key, new YamlScalarNode(string.Empty));
            }
            // Only scalar placeholders are converted here. Keep the actual captured children,
            // including explicit null flags and tags, instead of doing a YAML round-trip on them.
            result = new MappingDataNode(representation) { Tag = tag, IsNull = isNull };
            // The public Clear operation retains the constructor's key nodes. Add children in
            // order without the indexer's repeated linear lookup of every placeholder's index.
            result.Clear();
            foreach (var entry in entries)
            {
                result.Add(entry.Key, entry.Value);
                if (result.GetKeyNode(entry.Key).Tag != entry.Tag)
                    throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedKeyMetadata");
            }
        }
        else
        {
            result = new MappingDataNode(entries.Count) { Tag = tag, IsNull = isNull };
            foreach (var entry in entries) result.Add(entry.Key, entry.Value);
        }
        return result;
    }

    internal static bool HasTaggedKeys(DataNode node) => node switch
    {
        MappingDataNode mapping => mapping.Children.Any(entry => mapping.GetKeyNode(entry.Key).Tag != null || HasTaggedKeys(entry.Value)),
        SequenceDataNode sequence => sequence.Any(HasTaggedKeys),
        _ => false,
    };

    /// <summary>Detach known source nodes before handing them to an arbitrary native validator.</summary>
    internal static DataNode Clone(DataNode source, Func<bool> spend, int maximumDepth, int depth = 0)
    {
        if (!spend()) throw new KsProcgenCapturedPrototypeException("RoomEntityExtractionGraphBudget");
        if (depth > maximumDepth) throw new KsProcgenCapturedPrototypeException("RoomEntityOverrideDepthBudget");
        switch (source)
        {
            case ValueDataNode scalar:
                return new ValueDataNode(scalar.Value) { Tag = scalar.Tag, IsNull = scalar.IsNull };
            case SequenceDataNode sequence:
                var children = new SequenceDataNode { Tag = sequence.Tag, IsNull = sequence.IsNull };
                foreach (var child in sequence) children.Add(Clone(child, spend, maximumDepth, depth: depth + 1));
                return children;
            case MappingDataNode mapping:
                var entries = new List<(string Key, string? Tag, DataNode Value)>();
                foreach (var (key, value) in mapping.Children)
                {
                    if (!spend()) throw new KsProcgenCapturedPrototypeException("RoomEntityExtractionGraphBudget");
                    entries.Add((key, mapping.GetKeyNode(key).Tag, Clone(value, spend, maximumDepth, depth: depth + 1)));
                }
                return Create(entries, mapping.Tag, mapping.IsNull);
            default: throw new KsProcgenCapturedPrototypeException("UnsupportedRoomEntitySourceNode");
        }
    }

    internal static MappingDataNode WithoutType(MappingDataNode source) => Create(source.Children
        .Where(entry => entry.Key != "type")
        .Select(entry => (entry.Key, source.GetKeyNode(entry.Key).Tag, entry.Value)).ToArray(), source.Tag, source.IsNull);
    /// <summary>
    /// Native component loading uses a shallow child-over-parent overlay. Inputs here are private
    /// single-use prepared images; preserve their key tags without an engine Copy/TryAddCopy pass.
    /// This is not prototype inheritance processing or a clone of shared mutable source nodes.
    /// </summary>
    internal static MappingDataNode OverlayPrepared(MappingDataNode child, MappingDataNode parent) =>
        Create(child.Children.Select(entry => (entry.Key, child.GetKeyNode(entry.Key).Tag, entry.Value))
            .Concat(parent.Children.Where(entry => !child.Has(entry.Key))
                .Select(entry => (entry.Key, parent.GetKeyNode(entry.Key).Tag, entry.Value))).ToArray(), child.Tag, child.IsNull);
}
