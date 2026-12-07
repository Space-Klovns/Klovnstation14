using System.IO;
using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    private static readonly ResPath ImportsDirectory = new("/Procgen/Imports");

    internal bool TryImportProjectFile(string fileName, out KsProcgenProject? project, out string? key,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        project = null;
        key = null;
        issue = null;
        var dot = fileName.LastIndexOf('.');
        if (fileName.Length > 128 || dot <= 0 || fileName[dot..] is not (".yml" or ".yaml") ||
            fileName[..dot].Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
        {
            issue = new("ProjectImportName", "Use a YAML file name in the server project imports directory.");
            return false;
        }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var limits = new KsProcgenAuthoredDocumentLimits();
            using var input = _resources.UserData.OpenRead(ImportsDirectory / fileName);
            using var bounded = new KsProcgenProjectFileStream(input, limits.MaximumBytes, cancellationToken);
            using var sourceBytes = new MemoryStream();
            bounded.CopyTo(sourceBytes);
            if (!_documents.TryCapture(sourceBytes.ToArray(), out var source, out issue, limits: limits, cancellationToken: cancellationToken) ||
                !_documents.TryImportProject(source!, out var candidate, out issue, cancellationToken: cancellationToken) ||
                !_documents.TryExportProject(candidate!, out _, out issue, cancellationToken: cancellationToken) ||
                !TryStore(candidate!, source!, out key, out issue, cancellationToken)) return false;
            project = candidate;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { issue = new("ProjectStorageCancelled", "Project importing was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "The imported project exceeds its file allowance."); return false; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        { Log.Debug($"Project import failed: {exception}"); issue = new("ProjectImportFailed", "The project import file could not be read."); return false; }
    }
}
