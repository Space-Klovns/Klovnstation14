using System.Collections.Immutable;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    // Request-local immutable analysis only. No mutable native nodes or serializer results survive
    // a declaration replay, and a subsequent bind always decodes against its own captured limits.
    private sealed record AuthoredImage(char Kind, string? Tag, bool IsNull, string? Scalar,
        ImmutableArray<AuthoredImage> Children, ImmutableArray<AuthoredImageEntry> Entries);
    private sealed record AuthoredImageEntry(string Key, string? Tag, AuthoredImage Value);

    private static MappingDataNode MaterializeAuthoredDocument(KsProcgenAuthoredDocument source,
        CaptureWork work, CancellationToken cancellationToken, int? declarationIndex = null)
    {
        return (MappingDataNode) MaterializeAuthoredImage(
            ResolveAuthoredDeclarationImage(source, declarationIndex, work, cancellationToken), work, cancellationToken, 0);
    }

    private static AuthoredImage ResolveAuthoredDeclarationImage(KsProcgenAuthoredDocument source,
        int? index, CaptureWork work, CancellationToken cancellationToken)
    {
        var root = ResolveAuthoredImage(source, work, cancellationToken);
        SpendAuthoredImage(work, cancellationToken, 0);
        if (index is { } selected)
        {
            if (selected < 0 || selected > 65_535 || root.Kind != 'S' || root.IsNull || root.Tag != null || selected >= root.Children.Length)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredDeclarationSelection");
            root = root.Children[selected];
        }
        if (root.Kind != 'M' || root.IsNull)
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredDeclarationSelection");
        return root;
    }

    private static AuthoredImage ResolveAuthoredImage(KsProcgenAuthoredDocument source,
        CaptureWork work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (work.AuthoredImages.TryGetValue(source, out var image)) return image;
        work.SpendAuthoredInput(source.CanonicalBody.Length);
        if (!TryDecodeCanonicalBody(source.CanonicalBody, work.Limits, out var decoded, out var code,
                cancellationToken: cancellationToken))
            throw new KsProcgenCapturedPrototypeException(code!);
        if (decoded is not MappingDataNode && decoded is not SequenceDataNode)
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
        image = CaptureAuthoredImage(decoded, work, cancellationToken, 0);
        work.AuthoredImages.Add(source, image);
        return image;
    }

    private static AuthoredImage CaptureAuthoredImage(DataNode node, CaptureWork work,
        CancellationToken cancellationToken, int depth)
    {
        SpendAuthoredImage(work, cancellationToken, depth);
        switch (node)
        {
            case ValueDataNode scalar:
                return new('V', scalar.Tag, scalar.IsNull, scalar.Value, default, default);
            case SequenceDataNode sequence:
            {
                var children = ImmutableArray.CreateBuilder<AuthoredImage>(sequence.Count);
                foreach (var child in sequence) children.Add(CaptureAuthoredImage(child, work, cancellationToken, depth + 1));
                return new('S', sequence.Tag, sequence.IsNull, null, children.MoveToImmutable(), default);
            }
            case MappingDataNode mapping:
            {
                var entries = ImmutableArray.CreateBuilder<AuthoredImageEntry>(mapping.Count);
                foreach (var (key, value) in mapping.Children)
                    entries.Add(new(key, mapping.GetKeyNode(key).Tag, CaptureAuthoredImage(value, work, cancellationToken, depth + 1)));
                return new('M', mapping.Tag, mapping.IsNull, null, default, entries.MoveToImmutable());
            }
            default:
                throw new KsProcgenCapturedPrototypeException("UnsupportedPrototypeManifestBody");
        }
    }

    private static DataNode MaterializeAuthoredImage(AuthoredImage node, CaptureWork work,
        CancellationToken cancellationToken, int depth)
    {
        SpendAuthoredImage(work, cancellationToken, depth);
        switch (node.Kind)
        {
            case 'V':
                return new ValueDataNode(node.Scalar!) { Tag = node.Tag, IsNull = node.IsNull };
            case 'S':
            {
                var children = new DataNode[node.Children.Length];
                for (var index = 0; index < children.Length; index++)
                    children[index] = MaterializeAuthoredImage(node.Children[index], work, cancellationToken, depth + 1);
                return new SequenceDataNode(children) { Tag = node.Tag, IsNull = node.IsNull };
            }
            case 'M':
            {
                var entries = new (string Key, string? Tag, DataNode Value)[node.Entries.Length];
                for (var index = 0; index < entries.Length; index++)
                {
                    var entry = node.Entries[index];
                    entries[index] = (entry.Key, entry.Tag, MaterializeAuthoredImage(entry.Value, work, cancellationToken, depth + 1));
                }
                return KsProcgenTaggedMapping.Create(entries, node.Tag, node.IsNull);
            }
            default:
                throw new KsProcgenCapturedPrototypeException("UnsupportedPrototypeManifestBody");
        }
    }

    private static void SpendAuthoredImage(CaptureWork work, CancellationToken cancellationToken, int depth)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (depth > work.MaximumDepth)
            throw new KsProcgenCapturedPrototypeException("PrototypeManifestDepthBudget");
        if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
    }
}
