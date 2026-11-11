using System.IO;
using System.Threading;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Content.Server._KS14.Procedural;

internal enum KsProcgenYamlReadFailure : byte
{
    InvalidDocument, Alias, NodeBudget, DepthBudget, ScalarBudget, MappingKey, DuplicateKey, Cancelled, KeyMetadata,
}

/// <summary>
/// Reads one bounded declaration directly from events. Mapping keys retain their public tag nodes;
/// no upstream event-parser key storage, alias expansion or second full YAML parse is involved.
/// Limits count keys as nodes and collection nesting exactly as the former event preflight did.
/// </summary>
internal static class KsProcgenYamlDocumentReader
{
    internal static bool TryRead(TextReader source, int maximumNodes, int maximumDepth,
        int maximumScalarCharacters, out DataNode? root, out KsProcgenYamlReadFailure? failure,
        out int nodes, out bool semanticTags, CancellationToken cancellationToken = default)
    {
        root = null; failure = null; nodes = 0; semanticTags = false;
        if (maximumNodes is < 0 or > 1_048_576 || maximumDepth is < 1 or > 128 ||
            maximumScalarCharacters is < 1 or > 4_194_304)
        { failure = KsProcgenYamlReadFailure.InvalidDocument; return false; }
        var reader = new Reader(source, maximumNodes, maximumDepth, maximumScalarCharacters, cancellationToken);
        try
        {
            var parsed = reader.Read();
            cancellationToken.ThrowIfCancellationRequested();
            root = parsed;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { failure = KsProcgenYamlReadFailure.Cancelled; return false; }
        catch (ReadException exception)
        { failure = exception.Failure; return false; }
        catch (Exception exception) when (exception is YamlException or ArgumentException or
                                          NotSupportedException or InvalidOperationException)
        { failure = KsProcgenYamlReadFailure.InvalidDocument; return false; }
        finally
        {
            nodes = reader.Nodes;
            semanticTags = reader.SemanticTags;
        }
    }

    private sealed class ReadException(KsProcgenYamlReadFailure failure) : Exception
    {
        internal KsProcgenYamlReadFailure Failure { get; } = failure;
    }

    private sealed class Reader(TextReader source, int maximumNodes, int maximumDepth,
        int maximumScalarCharacters, CancellationToken cancellationToken)
    {
        private readonly Parser _parser = new(source);
        internal int Nodes { get; private set; }
        internal bool SemanticTags { get; private set; }

        internal DataNode Read()
        {
            Consume<StreamStart>();
            Consume<DocumentStart>();
            var root = ReadNode(0);
            Consume<DocumentEnd>();
            Consume<StreamEnd>();
            return root;
        }

        private T Consume<T>() where T : ParsingEvent
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _parser.Consume<T>();
        }

        private void Observe(NodeEvent node)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!node.Anchor.IsEmpty) throw new ReadException(KsProcgenYamlReadFailure.Alias);
            if (Nodes >= maximumNodes) throw new ReadException(KsProcgenYamlReadFailure.NodeBudget);
            Nodes++;
            SemanticTags |= !node.Tag.IsEmpty && !node.Tag.IsNonSpecific;
            if (node is Scalar scalar && scalar.Value.Length > maximumScalarCharacters)
                throw new ReadException(KsProcgenYamlReadFailure.ScalarBudget);
        }

        private DataNode ReadNode(int collectionDepth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_parser.Current is AnchorAlias) throw new ReadException(KsProcgenYamlReadFailure.Alias);
            if (_parser.Current is not NodeEvent node) throw new ReadException(KsProcgenYamlReadFailure.InvalidDocument);
            Observe(node);
            if (node is Scalar)
                return new ValueDataNode(Consume<Scalar>());
            if (collectionDepth >= maximumDepth) throw new ReadException(KsProcgenYamlReadFailure.DepthBudget);
            if (node is SequenceStart sequenceStart)
            {
                Consume<SequenceStart>();
                var sequence = new SequenceDataNode
                { Tag = Tag(sequenceStart), Start = sequenceStart.Start };
                while (_parser.Current is not SequenceEnd)
                    sequence.Add(ReadNode(collectionDepth + 1));
                sequence.End = Consume<SequenceEnd>().End;
                return sequence;
            }
            if (node is not MappingStart mappingStart) throw new ReadException(KsProcgenYamlReadFailure.InvalidDocument);
            Consume<MappingStart>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var entries = new List<(Scalar Key, DataNode Value)>();
            while (_parser.Current is not MappingEnd)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_parser.Current is AnchorAlias) throw new ReadException(KsProcgenYamlReadFailure.Alias);
                if (_parser.Current is not Scalar key) throw new ReadException(KsProcgenYamlReadFailure.MappingKey);
                Observe(key);
                Consume<Scalar>();
                if (!keys.Add(key.Value)) throw new ReadException(KsProcgenYamlReadFailure.DuplicateKey);
                entries.Add((key, ReadNode(collectionDepth + 1)));
            }
            var end = Consume<MappingEnd>();
            return CreateMapping(entries, mappingStart, end);
        }

        private MappingDataNode CreateMapping(IReadOnlyList<(Scalar Key, DataNode Value)> entries,
            MappingStart start, MappingEnd end)
        {
            // Use the supported representation constructor for key nodes only. Placeholders keep
            // this conversion shallow; actual children have already passed the bounded reader.
            var representation = new YamlMappingNode();
            foreach (var (key, _) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var scalar = new YamlScalarNode(key.Value) { Style = key.Style };
                if (!key.Tag.IsEmpty) scalar.Tag = key.Tag;
                representation.Add(scalar, new YamlScalarNode(string.Empty));
            }
            var result = new MappingDataNode(representation)
            { Tag = Tag(start), Start = start.Start, End = end.End };
            // Clear retains the public constructor's key nodes. Re-adding avoids the native
            // indexer's linear index lookup for every replaced placeholder in a large mapping.
            result.Clear();
            foreach (var (key, value) in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.Add(key.Value, value);
                var keyNode = result.GetKeyNode(key.Value);
                if (keyNode.Tag != Tag(key)) throw new ReadException(KsProcgenYamlReadFailure.KeyMetadata);
                keyNode.Start = key.Start;
                keyNode.End = key.End;
            }
            return result;
        }

        private static string? Tag(NodeEvent node) => node.Tag.IsEmpty ? null : node.Tag.Value;
    }
}
