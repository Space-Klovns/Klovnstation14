using System.Threading;
using System.Linq;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    /// <summary>Save exact owned native sources/recipes and expected source images, without runtime authority.</summary>
    public bool TrySaveWithSources(KsProcgenProject project, KsProcgenPrototypeManifest definitions,
        out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        key = null;
        if (!_documents.TryExportProject(project, out var source, out issue, cancellationToken: cancellationToken)) return false;
        return TrySaveNativeProject(project, source!, definitions, out key, out issue, cancellationToken);
    }

    public bool TrySaveSourceWithSources(KsProcgenAuthoredDocument source, KsProcgenPrototypeManifest definitions,
        out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        key = null; issue = null;
        if (source == null)
        { issue = new("InvalidAuthoredProject", "A captured project source is required."); return false; }
        if (!_documents.TryCapture(source.CopyBytes(), out var retained, out issue, cancellationToken: cancellationToken) ||
            !_documents.TryImportProject(retained!, out var project, out issue, cancellationToken: cancellationToken) ||
            !_documents.TryExportProject(project!, out _, out issue, cancellationToken: cancellationToken)) return false;
        return TrySaveNativeProject(project!, retained!, definitions, out key, out issue, cancellationToken);
    }

    private bool TrySaveNativeProject(KsProcgenProject project, KsProcgenAuthoredDocument source,
        KsProcgenPrototypeManifest definitions, out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        key = null; issue = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (project == null || definitions == null)
            { issue = new("InvalidProjectNativeSources", "A project and current captured native context are required."); return false; }
            if (!ProjectNativeCoverage(project, definitions, cancellationToken))
            { issue = new("ProjectNativeCoverageDrift", "Native inputs must cover all project content and utility candidates."); return false; }
            if (!_definitions.Matches(definitions, out issue, cancellationToken: cancellationToken)) return false;
            var saved = CapturePrototypeInputs(definitions, cancellationToken);
            if (!_definitions.Matches(definitions, out issue, cancellationToken: cancellationToken)) return false;
            return TryStore(project, source, out key, out issue, cancellationToken, nativeInputs: saved);
        }
        catch (OperationCanceledException)
        { issue = new("ProjectStorageCancelled", "Native project saving was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Native project attachments exceed their supported capture allowance."); return false; }
        catch (Exception exception)
        { Log.Debug($"Native project source save failed: {exception}"); issue = new("ProjectSaveFailed", "Native project source declarations could not be saved."); return false; }
    }

    /// <summary>Legacy files return no native attachments; new files rebuild and rebind sources in the receiving context.</summary>
    public bool TryLoadWithSources(string key, out KsProcgenProject? project, out KsProcgenAuthoredDocument? source,
        out KsProcgenPrototypeManifest? definitions, out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        TryLoadStored(key, out project, out source, out definitions, out _, out issue, allowNativeSources: true, allowRoomMaps: false, cancellationToken);
    private static bool ProjectNativeCoverage(KsProcgenProject project, KsProcgenPrototypeManifest definitions,
        CancellationToken cancellationToken)
    {
        var bodies = definitions.Bodies.Where(body => body.Kind is KsProcgenPrototypeBodyKind.Entity or KsProcgenPrototypeBodyKind.Tile)
            .Select(body => (body.Kind, body.PrototypeId)).ToHashSet();
        var budget = new ArchiveBudget(cancellationToken);
        foreach (var id in KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project))
        { budget.Entry(); if (!bodies.Contains((KsProcgenPrototypeBodyKind.Entity, id))) return false; }
        foreach (var id in KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project))
        { budget.Entry(); if (!bodies.Contains((KsProcgenPrototypeBodyKind.Tile, id))) return false; }
        return true;
    }
}
