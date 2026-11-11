using System.Threading;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    /// <summary>One physical immutable document per archive; every role retains a bounded explicit reference.</summary>
    private sealed class SourceArchiveDocumentsWriter(StoredPrototypeInputs archive, ArchiveBudget budget,
        CancellationToken cancellationToken)
    {
        private readonly KsProcgenAuthoredDocumentInventory _documents = new(maximumDocuments: MaximumArchiveEntries,
            maximumBytes: MaximumAttachmentBytes, cancellationToken: cancellationToken);

        internal StoredSourceDocument Store(KsProcgenAuthoredDocument source)
        {
            budget.Entry();
            var index = _documents.Intern(source);
            if (index == archive.Documents.Count) archive.Documents.Add(StoreDocument(source, budget));
            return new() { DocumentIndex = index };
        }
    }

    /// <summary>Rehydrate each table document once, preserving exact bytes and rejecting ambiguous references.</summary>
    private sealed class SourceArchiveDocumentsReader
    {
        private readonly KsProcgenProjectLibrarySystem _owner;
        private readonly StoredPrototypeInputs _archive;
        private readonly ArchiveBudget _budget;
        private readonly CancellationToken _cancellationToken;
        private readonly List<KsProcgenAuthoredDocument> _documents = new();
        private readonly HashSet<int> _used = new();

        internal SourceArchiveDocumentsReader(KsProcgenProjectLibrarySystem owner, StoredPrototypeInputs archive,
            ArchiveBudget budget, CancellationToken cancellationToken)
        {
            _owner = owner; _archive = archive; _budget = budget; _cancellationToken = cancellationToken;
            if (archive.SchemaVersion < 5 && archive.Documents.Count != 0)
                throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceDocumentTable");
            var unique = new KsProcgenAuthoredDocumentInventory(maximumDocuments: MaximumArchiveEntries,
                maximumBytes: MaximumAttachmentBytes, cancellationToken: cancellationToken);
            foreach (var entry in archive.Documents)
            {
                var document = owner.LoadDocument(entry, budget, cancellationToken);
                if (unique.Intern(document) != _documents.Count)
                    throw new KsProcgenCapturedPrototypeException("DuplicateProjectSourceDocument");
                _documents.Add(document);
            }
        }

        internal KsProcgenAuthoredDocument Load(StoredSourceDocument source)
        {
            if (_archive.SchemaVersion < 5) return _owner.LoadDocument(source, _budget, _cancellationToken);
            _budget.Entry();
            if (source?.DocumentIndex is not { } index || source.Bytes == null || source.Bytes.Length != 0 ||
                source.ByteHash != string.Empty || source.CanonicalHash != string.Empty || index < 0 || index >= _documents.Count)
                throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceDocumentReference");
            _used.Add(index);
            return _documents[index];
        }

        internal void VerifyAllUsed()
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (_used.Count != _documents.Count)
                throw new KsProcgenCapturedPrototypeException("UnreferencedProjectSourceDocument");
        }
    }
}
