using System.Collections;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Sequence;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    private static bool NeedsTimeOffsetAudit(KsProcgenDataFieldSchema field) =>
        KsProcgenStaticTimeOffsetCodec.Matches(field.FieldType, field.CustomSerializer) ||
        KsProcgenStaticTimeOffsetCodec.Sequence(field.FieldType, field.CustomSerializer, out _);

    private void AuditTimeOffset(KsProcgenDataFieldSchema field, object? value, int depth, DataNode? encoded = null)
    {
        Spend(depth);
        if (field.Include) throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedTimeOffsetInclude", detail: field.MemberName);
        if (value == null)
        {
            if (encoded != null && !encoded.IsNull) EncodingFailure();
            return;
        }
        if (KsProcgenStaticTimeOffsetCodec.Matches(field.FieldType, field.CustomSerializer))
        {
            RequireZero(value);
            if (encoded != null && !KsProcgenStaticTimeOffsetCodec.EncodedZero(encoded)) EncodingFailure();
            return;
        }
        // These exact native wrappers enumerate the concrete BCL input. Do not infer storage
        // correspondence from a subclass's unrelated IEnumerable implementation.
        if (value.GetType() != field.FieldType || value is not IEnumerable entries)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedTimeOffsetCollection", detail: field.MemberName);
        var sequence = encoded as SequenceDataNode;
        if (encoded != null && (sequence == null || sequence.IsNull)) EncodingFailure();
        var index = 0;
        foreach (var entry in entries)
        {
            Spend(depth + 1);
            RequireZero(entry);
            if (sequence != null && (index >= sequence.Count || !KsProcgenStaticTimeOffsetCodec.EncodedZero(sequence[index]))) EncodingFailure();
            index++;
        }
        if (sequence != null && index != sequence.Count) EncodingFailure();

        void RequireZero(object? actual)
        {
            if (actual is not TimeSpan time || time != TimeSpan.Zero)
                throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedTimeOffsetDefault", detail: field.MemberName);
        }
        void EncodingFailure() => throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedTimeOffsetEncoding", detail: field.MemberName);
    }
}
