using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    private static bool KnownSpec<T>() => typeof(T) == typeof(KsProcgenContentDraftSpec) ||
        typeof(T) == typeof(KsProcgenUtilityDraftSpec) || typeof(T) == typeof(KsProcgenLayoutDraftSpec) ||
        typeof(T) == typeof(KsProcgenProjectSpec);

    private static bool CompleteImport<T>(ref T? captured, out KsProcgenIssue? issue,
        CancellationToken cancellationToken) where T : class
    {
        issue = null;
        if (!cancellationToken.IsCancellationRequested) return true;
        captured = null;
        issue = new("AuthoredSourceCancelled", "Authoring source import was cancelled.");
        return false;
    }

    /// <summary>Only four fixed authoring DTO roots can enter generated deserialization.</summary>
    private bool TryReadSpecObservedCore<T>(KsProcgenAuthoredDocument document, string kind, out T? spec,
        out KsProcgenIssue? issue, CancellationToken cancellationToken) where T : class
    {
        spec = null; issue = null;
        if (!KnownSpec<T>() || document == null || document.HasSemanticTags)
        { issue = new("UnsupportedAuthored" + kind + "Tag", "Typed authoring import does not execute YAML type or inheritance tags."); return false; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!KsProcgenPrototypeManifestSystem.TryDecodeCanonicalBody(document.CanonicalBody, CanonicalLimits(document.Limits),
                    out var root, out var code) || root is not MappingDataNode)
            { issue = new(code ?? "InvalidAuthored" + kind + "Root", "Typed authoring source requires a mapping document."); return false; }
            var context = new ContentContext(_serialization);
            var work = 0;
            bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return ++work <= document.Limits.MaximumNodes; }
            var validation = _validation.Validate(typeof(T), root, context, Spend, document.Limits.MaximumDepth);
            if (!validation.Valid)
            { issue = new("InvalidAuthored" + kind + "Fields", "Authoring source contains unknown, incompatible or over-budget fields."); return false; }
            spec = _serialization.Read<T>(root, context: context, notNullableOverride: true);
            cancellationToken.ThrowIfCancellationRequested();
            return true;
        }
        catch (OperationCanceledException)
        { spec = null; issue = new("AuthoredSourceCancelled", "Authoring source import was cancelled."); return false; }
        catch (Exception exception)
        {
            spec = null; Log.Debug($"{kind} source import failed: {exception}");
            issue = new("InvalidAuthored" + kind, "Source could not construct its closed authoring model."); return false;
        }
    }

    private bool TryWriteSpecObservedCore<T>(T spec, string kind, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken) where T : class
    {
        document = null; issue = null;
        if (!KnownSpec<T>() || spec == null)
        { issue = new("InvalidAuthored" + kind, "A known captured authoring model is required."); return false; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var context = new ContentContext(_serialization);
            var limits = new KsProcgenAuthoredDocumentLimits();
            var root = new KsProcgenCapturedDataWriter(_serialization, context, limits.MaximumNodes, limits.MaximumDepth, cancellationToken: cancellationToken, readCheckpoint: _readOperations.ReadCheckpoint).Write(typeof(T), spec);
            using var text = new KsProcgenBoundedSourceWriter(limits.MaximumBytes, cancellationToken);
            root.Write(text);
            return TryCapture(Utf8.GetBytes(text.ToString()), out document, out issue, limits: limits, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredSourceCancelled", "Authoring source export was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Authoring source export exceeded its supported capture allowance."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"{kind} source export failed: {exception}");
            issue = new("InvalidAuthored" + kind, "Authoring source could not be exported through supported public codecs."); return false;
        }
    }

    private bool TryMatchSpecsObservedCore<T>(T expected, T actual, string kind, out KsProcgenIssue? issue,
        CancellationToken cancellationToken) where T : class
    {
        issue = null;
        if (!KnownSpec<T>() || expected == null || actual == null)
        { issue = new("InvalidAuthored" + kind, "Known authoring models are required for comparison."); return false; }
        try
        {
            var limits = new KsProcgenAuthoredDocumentLimits();
            var context = new ContentContext(_serialization);
            string Canonical(T spec)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var root = new KsProcgenCapturedDataWriter(_serialization, context, limits.MaximumNodes, limits.MaximumDepth, cancellationToken: cancellationToken, readCheckpoint: _readOperations.ReadCheckpoint).Write(typeof(T), spec);
                if (!KsProcgenPrototypeManifestSystem.TryCanonicalBody(root, CanonicalLimits(limits), out var body, out var code, out _, out _))
                    throw new KsProcgenCapturedPrototypeException(code!);
                cancellationToken.ThrowIfCancellationRequested();
                return body!;
            }
            if (StringComparer.Ordinal.Equals(Canonical(expected), Canonical(actual))) return true;
            issue = new("Authored" + kind + "RoundtripDrift", "Source changed its complete captured authoring image."); return false;
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredSourceCancelled", "Authoring source comparison was cancelled."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"{kind} source comparison failed: {exception}");
            issue = new("InvalidAuthored" + kind, "Complete authoring images could not be compared."); return false;
        }
    }
}
