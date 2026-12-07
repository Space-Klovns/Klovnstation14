using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Detached file-entry description for role selection, not a native binding or publication receipt.</summary>
public sealed record KsProcgenAuthoredDeclarationInfo(KsProcgenAuthoredPrototypeLayer Selection, string Kind,
    IReadOnlyList<string> PrototypeIds, bool VariantFamily);

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>Inspect bounded entry headers while retaining the exact source and explicit entry indexes.</summary>
    private bool TryDescribeAuthoredDocumentObservedCore(KsProcgenAuthoredDocument source,
        out IReadOnlyList<KsProcgenAuthoredDeclarationInfo>? declarations, out KsProcgenIssue? issue,
        KsProcgenPrototypeManifestLimits? limits = null, CancellationToken cancellationToken = default)
    {
        declarations = null; issue = null; limits ??= new();
        if (source == null || !ValidLimits(limits) || source.ByteCount > limits.MaximumOwnedSourceBytes)
        { issue = new("InvalidAuthoredPrototypeDescription", "A bounded owned document and valid inspection limits are required."); return false; }
        try
        {
            var work = new CaptureWork(limits, cancellationToken: cancellationToken,
                replayAllowance: new AuthoredReplayBudget(limits, cancellationToken).Authored, readCheckpoint: _readOperations.ReadCheckpoint);
            work.SpendReplayBytes(source.ByteCount);
            var image = ResolveAuthoredImage(source, work, cancellationToken);
            if (image.IsNull || image.Tag != null)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
            var result = new List<KsProcgenAuthoredDeclarationInfo>();
            var identifiers = 0;
            if (image.Kind == 'M') Add(null);
            else if (image.Kind == 'S')
                for (var index = 0; index < image.Children.Length; index++) Add(index);
            else throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
            cancellationToken.ThrowIfCancellationRequested();
            declarations = Array.AsReadOnly(result.ToArray());
            return true;

            void Add(int? index)
            {
                SpendAuthoredImage(work, cancellationToken, 0);
                if (result.Count >= limits.MaximumDefinitions)
                    throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
                var entry = ReadAuthoredDocumentEntry(new(source, DeclarationIndex: index), work, cancellationToken);
                var variants = ReadAuthoredVariantIds(entry.Image, work, cancellationToken);
                ImmutableArray<string> ids;
                if (variants is { } family) ids = family;
                else
                {
                    var id = FindAuthoredField(entry.Image, "id", work, cancellationToken)?.Value;
                    if (id is not { Kind: 'V', IsNull: false } || !SourceId(id.Scalar))
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
                    ids = [id.Scalar!];
                }
                if (ids.Length > limits.MaximumReferences - identifiers)
                    throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
                identifiers += ids.Length;
                result.Add(new(entry.Selection, entry.Kind, Array.AsReadOnly(ids.ToArray()), variants != null));
            }
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredPrototypeSetCancelled", "Owned prototype inspection was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Owned prototype headers exceed their supported inspection allowance."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Owned prototype document inspection failed: {exception}");
            issue = new("InvalidAuthoredPrototypeDescription", "Owned prototype headers could not be described."); return false;
        }
    }
}
