using System.Collections.Immutable;
using System.Text;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private sealed record AuthoredVariantFamily(ImmutableArray<string> Ids, ImmutableDictionary<string, int> Indices);

    private sealed class AuthoredChoiceCache
    {
        public readonly Dictionary<AuthoredImage, ImmutableArray<string>> Scalars = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<AuthoredImage, ImmutableArray<ImmutableArray<string>>> Sequences = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<AuthoredImage, AuthoredVariantFamily> Families = new(ReferenceEqualityComparer.Instance);
    }

    private ImmutableArray<string>? ReadAuthoredVariantIds(AuthoredImage root, CaptureWork work,
        CancellationToken cancellationToken)
    {
        if (work.AuthoredChoices.Families.TryGetValue(root, out var cached)) return cached.Ids;
        var header = FindAuthoredField(root, "id", work, cancellationToken);
        if (header?.Value is not { Kind: 'M', Tag: AuthoredVariantTag } variants) return null;
        var values = FindAuthoredField(variants, VariantValuesFieldAttribute.Name, work, cancellationToken)?.Value;
        if (header.Tag != null || values is not { Kind: 'S' } || values.Children.Length == 0 ||
            values.Children.Length > work.Limits.MaximumDefinitions)
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantIds");
        var ids = ReadAuthoredScalarChoices(values, work, cancellationToken);
        var indices = ImmutableDictionary.CreateBuilder<string, int>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            SpendAuthoredImage(work, cancellationToken, 0);
            if (!SourceId(id) || !indices.TryAdd(id, indices.Count))
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantIds");
        }
        work.AuthoredChoices.Families.Add(root, new(ids, indices.ToImmutable()));
        return ids;
    }

    private MappingDataNode ProjectAuthoredVariant(MappingDataNode root, KsProcgenAuthoredDocument source,
        string id, int? index, CaptureWork work, CancellationToken cancellationToken, int? declarationIndex = null)
    {
        if (index == null)
        {
            if (!root.TryGet<ValueDataNode>("id", out var scalar) || scalar.IsNull || scalar.Value != id)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
            return root;
        }
        var image = ResolveAuthoredDeclarationImage(source, declarationIndex, work, cancellationToken);
        var ids = ReadAuthoredVariantIds(image, work, cancellationToken);
        if (index < 0 || ids == null || index >= ids.Value.Length || ids.Value[index.Value] != id)
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantSelection");
        var projected = (MappingDataNode) ProjectAuthoredVariantNode(image, index.Value, work, cancellationToken, 0);
        if (!projected.TryGet<ValueDataNode>("id", out var projectedId) || projectedId.IsNull || projectedId.Value != id)
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantIds");
        if (!work.Write(projected, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
        return projected;
    }

    private MappingDataNode ProjectAuthoredOverlayVariant(MappingDataNode root, KsProcgenAuthoredDocument source,
        string id, CaptureWork work, CancellationToken cancellationToken, int? declarationIndex = null)
    {
        var image = ResolveAuthoredDeclarationImage(source, declarationIndex, work, cancellationToken);
        var ids = ReadAuthoredVariantIds(image, work, cancellationToken);
        if (ids == null) return ProjectAuthoredVariant(root, source, id, null, work, cancellationToken, declarationIndex: declarationIndex);
        SpendAuthoredImage(work, cancellationToken, 0);
        if (!work.AuthoredChoices.Families[image].Indices.TryGetValue(id, out var index))
            throw new KsProcgenCapturedPrototypeException("AuthoredOverlayVariantTargetMissing");
        return ProjectAuthoredVariant(root, source, id, index, work, cancellationToken, declarationIndex: declarationIndex);
    }

    private DataNode ProjectAuthoredVariantNode(AuthoredImage node, int index, CaptureWork work,
        CancellationToken cancellationToken, int depth)
    {
        SpendAuthoredImage(work, cancellationToken, depth);
        if (node.Kind == 'M')
        {
            var entries = new (string Key, string? Tag, DataNode Value)[node.Entries.Length];
            for (var childIndex = 0; childIndex < entries.Length; childIndex++)
            {
                var entry = node.Entries[childIndex];
                var child = entry.Value;
                if (child is { Kind: 'M', Tag: AuthoredVariantTag })
                {
                    if (entry.Tag != null) throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredVariantKeyMetadata");
                    var selected = SelectAuthoredVariant(child, index, work, cancellationToken, depth + 1);
                    if (!work.Write(selected, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
                    entries[childIndex] = (entry.Key, null, selected);
                }
                else entries[childIndex] = (entry.Key, entry.Tag,
                    ProjectAuthoredVariantNode(child, index, work, cancellationToken, depth + 1));
            }
            return KsProcgenTaggedMapping.Create(entries, node.Tag, node.IsNull);
        }
        if (node.Kind == 'S')
        {
            var children = new DataNode[node.Children.Length];
            for (var childIndex = 0; childIndex < children.Length; childIndex++)
                children[childIndex] = ProjectAuthoredVariantNode(node.Children[childIndex], index, work, cancellationToken, depth + 1);
            return new SequenceDataNode(children) { Tag = node.Tag, IsNull = node.IsNull };
        }
        return new ValueDataNode(node.Scalar!) { Tag = node.Tag, IsNull = node.IsNull };
    }

    private DataNode SelectAuthoredVariant(AuthoredImage variant, int index, CaptureWork work,
        CancellationToken cancellationToken, int depth)
    {
        SpendAuthoredImage(work, cancellationToken, depth);
        // Match native precedence; an invalid sequences field must not fall back to values.
        if (FindAuthoredField(variant, VariantSequencesFieldAttribute.Name, work, cancellationToken) is { } sequences)
        {
            var values = ReadAuthoredSequenceChoices(sequences.Value, work, cancellationToken);
            if (index >= values.Length || values[index].IsDefault)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantData");
            var selected = values[index];
            var children = new DataNode[selected.Length];
            for (var child = 0; child < children.Length; child++)
            {
                SpendAuthoredImage(work, cancellationToken, depth + 1);
                children[child] = new ValueDataNode(selected[child]);
            }
            return new SequenceDataNode(children);
        }
        if (FindAuthoredField(variant, VariantValuesFieldAttribute.Name, work, cancellationToken) is { } scalars)
        {
            var values = ReadAuthoredScalarChoices(scalars.Value, work, cancellationToken);
            if (index >= values.Length) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantData");
            return new ValueDataNode(values[index]);
        }
        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantData");
    }

    private ImmutableArray<string> ReadAuthoredScalarChoices(AuthoredImage input, CaptureWork work,
        CancellationToken cancellationToken)
    {
        if (work.AuthoredChoices.Scalars.TryGetValue(input, out var cached)) return cached;
        ChargeAuthoredVariantInput(input, work, cancellationToken, 0);
        var node = MaterializeAuthoredImage(input, work, cancellationToken, 0);
        var values = _serializationManager.Read<string[]>(node, context: new PrototypeContext(_serializationManager,
            cancellationToken: cancellationToken), skipHook: true, notNullableOverride: true);
        var result = ImmutableArray.CreateBuilder<string>(values.Length);
        foreach (var value in values)
        {
            SpendAuthoredImage(work, cancellationToken, 0);
            result.Add(value);
        }
        var owned = result.MoveToImmutable();
        work.AuthoredChoices.Scalars.Add(input, owned);
        return owned;
    }

    private ImmutableArray<ImmutableArray<string>> ReadAuthoredSequenceChoices(AuthoredImage input, CaptureWork work,
        CancellationToken cancellationToken)
    {
        if (work.AuthoredChoices.Sequences.TryGetValue(input, out var cached)) return cached;
        ChargeAuthoredVariantInput(input, work, cancellationToken, 0);
        var node = MaterializeAuthoredImage(input, work, cancellationToken, 0);
        var values = _serializationManager.Read<string[][]>(node, context: new PrototypeContext(_serializationManager,
            cancellationToken: cancellationToken), skipHook: true, notNullableOverride: true);
        var result = ImmutableArray.CreateBuilder<ImmutableArray<string>>(values.Length);
        foreach (var row in values)
        {
            SpendAuthoredImage(work, cancellationToken, 0);
            if (row == null) { result.Add(default); continue; }
            var ownedRow = ImmutableArray.CreateBuilder<string>(row.Length);
            foreach (var value in row)
            {
                SpendAuthoredImage(work, cancellationToken, 0);
                ownedRow.Add(value);
            }
            result.Add(ownedRow.MoveToImmutable());
        }
        var owned = result.MoveToImmutable();
        work.AuthoredChoices.Sequences.Add(input, owned);
        return owned;
    }

    private static AuthoredImageEntry? FindAuthoredField(AuthoredImage node, string key, CaptureWork work,
        CancellationToken cancellationToken)
    {
        if (node.Kind != 'M') return null;
        foreach (var entry in node.Entries)
        {
            SpendAuthoredImage(work, cancellationToken, 0);
            if (entry.Key == key) return entry;
        }
        return null;
    }

    private static void ChargeAuthoredVariantInput(AuthoredImage node, CaptureWork work,
        CancellationToken cancellationToken, int depth)
    {
        SpendAuthoredImage(work, cancellationToken, depth);
        if (node.Kind == 'S')
            foreach (var child in node.Children) ChargeAuthoredVariantInput(child, work, cancellationToken, depth + 1);
        else if (node.Kind != 'V') throw new KsProcgenCapturedPrototypeException("InvalidAuthoredVariantData");
    }
}
