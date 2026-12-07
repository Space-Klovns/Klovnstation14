using System.Collections;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private DataNode WriteFlagCollection(KsProcgenDataFieldSchema field, object? value, int depth)
    {
        Spend(depth);
        if (field.Include || !KsProcgenFlagCodecSchema.Collection(field.FieldType, field.CustomSerializer, out var codec))
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFlagCollectionCodec");
        if (value == null) return ValueDataNode.Null();
        if (value.GetType() != field.FieldType || value is not IEnumerable entries)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFlagCollectionStorage");
        var sequence = new SequenceDataNode();
        foreach (var entry in entries)
        {
            Spend(depth + 1);
            if (entry is not int mask) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedFlagType");
            var names = new List<string>();
            foreach (var flag in (SequenceDataNode) WriteFlags(codec!, mask))
            {
                Spend(depth + 1);
                names.Add(((ValueDataNode) flag).Value);
            }
            // Native custom array/list/queue/set readers cast each child to ValueDataNode.
            // Enum.Parse accepts the comma-separated form, and numeric zero preserves the
            // empty mask even when the enum has no named zero. Do not emit nested sequences.
            sequence.Add(new ValueDataNode(names.Count == 0 ? "0" : string.Join(", ", names)));
        }
        return sequence;
    }
}
