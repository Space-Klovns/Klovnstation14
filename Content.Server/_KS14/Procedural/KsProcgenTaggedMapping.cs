using System.Linq;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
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
        string? tag, bool isNull)
    {
        MappingDataNode result;
        if (entries.Any(entry => entry.Tag != null))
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
            foreach (var entry in entries) result[entry.Key] = entry.Value;
        }
        else
        {
            result = new MappingDataNode(entries.Count) { Tag = tag, IsNull = isNull };
            foreach (var entry in entries) result.Add(entry.Key, entry.Value);
        }
        return result;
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
