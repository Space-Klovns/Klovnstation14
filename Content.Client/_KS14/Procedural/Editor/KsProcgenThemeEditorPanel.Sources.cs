using Content.Shared._KS14.Procedural.Editor;

namespace Content.Client._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeEditorPanel
{
    public event Action<KsProcgenThemeSourceOpen>? SourceRequested;
    private Guid? _sourcePending;
    private string _inspectionKey = string.Empty;

    private void InitializeSourceControls()
    {
        InspectSource.OnPressed += _ =>
        {
            if (!_loaded || _sourcePending != null || _inspectionKey.Length == 0) return;
            _sourcePending = Guid.NewGuid();
            InspectSource.Disabled = true;
            SourceRequested?.Invoke(new()
            {
                DocumentId = _documentId, ExpectedRevision = _revision, OperationId = _sourcePending.Value,
            });
        };
    }

    private void ApplySourceState(KsProcgenThemeEditorState state)
    {
        _inspectionKey = state.InspectionKey;
        if (_sourcePending == state.SourceOpenAcknowledged) _sourcePending = null;
        InspectSource.Disabled = _sourcePending != null || _inspectionKey.Length == 0;
        SourceOpenStatus.Visible = state.SourceOpenIssue.Length != 0;
        SourceOpenStatus.SetMessage(Loc.GetString("ks-procgen-source-open-error", ("reason", state.SourceOpenIssue)));
    }
}
