using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorEui
{
    private Guid _sourceOpenAcknowledged;
    private string _sourceOpenIssue = string.Empty;
    private string InspectionKey => _savedKey.Length != 0 ? _savedKey : _loadKey ?? string.Empty;

    private void OpenSourceInspector(KsProcgenThemeSourceOpen request)
    {
        if (_sceneEditorClosed) return;
        if (request.DocumentId == _documentId && request.OperationId != Guid.Empty && request.OperationId == _sourceOpenAcknowledged)
        { StateDirty(); return; }
        _sourceOpenAcknowledged = request.OperationId;
        if (request.OperationId == Guid.Empty || request.DocumentId != _documentId || request.ExpectedRevision != _revision)
            _sourceOpenIssue = "SourceInspectorDraftConflict";
        else if (InspectionKey.Length == 0)
            _sourceOpenIssue = "SourceInspectorSavedRevisionRequired";
        else if (!_entities.System<KsProcgenThemeSourceWorkspaceSystem>().Open(Player, InspectionKey, out var issue))
            _sourceOpenIssue = issue!.Code;
        else _sourceOpenIssue = string.Empty;
        StateDirty();
    }
}
