using System.Globalization;
using System.Linq;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

/// <summary>Explicit owned-layer index syntax; no private native partial-loader access.</summary>
internal static class KsProcgenAuthoredOverlayIndex
{
    internal static string? CombineCommand(DataNode node)
    {
        if (Prefix(node.Tag, "!CombineIndex:")) return node.Tag;
        if (node is MappingDataNode map && map.Count != 0)
        {
            var tag = map.GetKeyNode(map.Keys.First()).Tag;
            if (Prefix(tag, "!CombineIndex:")) return tag;
        }
        return null;
    }
    internal static bool Prefix(string? tag, string prefix) => tag?.StartsWith(prefix, StringComparison.Ordinal) == true;
    internal static int Parse(string tag, string prefix, int count)
    {
        var text = tag.AsSpan(prefix.Length);
        var fromEnd = text.StartsWith("-", StringComparison.Ordinal);
        if (fromEnd) text = text[1..];
        if (text.IsEmpty || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var offset))
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredOverlayIndex");
        // Use wide arithmetic before clamping; malformed indexes never wrap around.
        var index = fromEnd ? (long) count - offset : offset;
        return (int) Math.Clamp(index, 0L, count);
    }
    internal static DataNode Payload(DataNode node, string command)
    {
        var tag = node.Tag == command ? null : node.Tag;
        return node switch
        {
            MappingDataNode map => KsProcgenTaggedMapping.Create(map.Children.Select((pair, index) =>
                (pair.Key, index == 0 && map.GetKeyNode(pair.Key).Tag == command ? null : map.GetKeyNode(pair.Key).Tag,
                    pair.Value)).ToArray(), tag, map.IsNull),
            SequenceDataNode sequence => new SequenceDataNode(sequence) { Tag = tag, IsNull = sequence.IsNull },
            ValueDataNode scalar => new ValueDataNode(scalar.Value) { Tag = tag, IsNull = scalar.IsNull },
            _ => throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredOverlayShape"),
        };
    }
}
