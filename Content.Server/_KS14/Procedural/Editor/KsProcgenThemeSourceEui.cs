using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared.Administration;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Eui;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Permission-checked navigation over one immutable inspected record.</summary>
public sealed partial class KsProcgenThemeSourceEui : BaseEui
{
    [Dependency] private IAdminManager _admins = default!;
    private readonly string _key;
    private readonly KsProcgenThemeSourceInspection _inspection;
    private readonly Action<KsProcgenThemeSourceEui> _closedCallback;
    private readonly Func<KsProcgenThemeRecoverySeed, string?> _recover;
    private bool _recoveryOpened;
    private readonly Guid _viewId = Guid.NewGuid();
    private readonly string[] _content;
    private readonly string[] _utilities;
    private int _viewRevision;
    private int _page;
    private KsProcgenThemeSourceKind _kind;
    private Guid _acknowledgedOperation;
    private string _requestIssue = string.Empty;
    private bool _closed;

    internal KsProcgenThemeSourceEui(string key, KsProcgenThemeSourceInspection inspection, Action<KsProcgenThemeSourceEui> closed,
        Func<KsProcgenThemeRecoverySeed, string?> recover)
    {
        IoCManager.InjectDependencies(this);
        _key = key; _inspection = inspection; _closedCallback = closed; _recover = recover;
        _content = KsProcgenThemeSourcePages.Capture(inspection.Content.Text);
        _utilities = KsProcgenThemeSourcePages.Capture(inspection.Utilities.Text);
    }

    public override void Opened()
    {
        base.Opened();
        _admins.OnPermsChanged += OnPermissionsChanged;
        if (!_admins.HasAdminFlag(Player, AdminFlags.Mapping)) { Close(); return; }
        StateDirty();
    }

    public override void Closed()
    {
        if (_closed) return;
        _closed = true;
        _admins.OnPermsChanged -= OnPermissionsChanged;
        _closedCallback(this);
        base.Closed();
    }

    private void OnPermissionsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_admins.HasAdminFlag(Player, AdminFlags.Mapping)) Close();
    }

    public override void HandleMessage(EuiMessageBase message)
    {
        if (_closed) return;
        if (message is CloseEuiMessage) { base.HandleMessage(message); return; }
        if (!_admins.HasAdminFlag(Player, AdminFlags.Mapping)) { Close(); return; }
        if (message is KsProcgenThemeSourceRecover recovery) { Recover(recovery); return; }
        if (message is not KsProcgenThemeSourceNavigate request) return;
        if (request.ViewId != _viewId || request.OperationId == Guid.Empty)
        { _requestIssue = "SourceViewMismatch"; _acknowledgedOperation = request.OperationId; StateDirty(); return; }
        if (_acknowledgedOperation == request.OperationId) { StateDirty(); return; }
        _acknowledgedOperation = request.OperationId;
        if (request.ExpectedRevision != _viewRevision || _viewRevision == int.MaxValue)
            _requestIssue = "SourceViewRevisionConflict";
        else if (!Enum.IsDefined(request.Kind) || request.Page < 0 ||
            request.Page >= (request.Kind == KsProcgenThemeSourceKind.Content ? _content.Length : _utilities.Length))
            _requestIssue = "SourcePageInvalid";
        else
        {
            _kind = request.Kind; _page = request.Page; _viewRevision++;
            _requestIssue = string.Empty;
        }
        StateDirty();
    }

    private void Recover(KsProcgenThemeSourceRecover request)
    {
        if (request.ViewId != _viewId || request.OperationId == Guid.Empty)
        { _requestIssue = "SourceViewMismatch"; _acknowledgedOperation = request.OperationId; StateDirty(); return; }
        if (_acknowledgedOperation == request.OperationId) { StateDirty(); return; }
        _acknowledgedOperation = request.OperationId;
        if (request.ExpectedRevision != _viewRevision || _viewRevision == int.MaxValue)
            _requestIssue = "SourceViewRevisionConflict";
        else if (_recoveryOpened) _requestIssue = "ThemeRecoveryAlreadyOpened";
        else if (_inspection.Recovery == null) _requestIssue = _inspection.RecoveryIssue?.Code ?? "ThemeRecoveryUnavailable";
        else
        {
            _requestIssue = _recover(_inspection.Recovery) ?? string.Empty;
            if (_requestIssue.Length == 0) { _recoveryOpened = true; _viewRevision++; }
        }
        StateDirty();
    }

    public override EuiStateBase GetNewState()
    {
        var selected = _kind == KsProcgenThemeSourceKind.Content ? _inspection.Content : _inspection.Utilities;
        var pages = _kind == KsProcgenThemeSourceKind.Content ? _content : _utilities;
        return new KsProcgenThemeSourceState
        {
            ViewId = _viewId, ViewRevision = _viewRevision, AcknowledgedOperation = _acknowledgedOperation,
            Key = _key, DocumentId = _inspection.DocumentId.ToString("N"), Revision = _inspection.Revision,
            SchemaVersion = _inspection.SchemaVersion, Kind = _kind, Page = _page, Pages = pages.Length,
            Text = pages[_page], HasOriginalText = selected.Text != null,
            IntegrityIssue = selected.Issue?.Code ?? (selected.Captured == null || selected.Text == null ? "SourceEvidenceUnavailable" : string.Empty), AuthoringIssue = _inspection.AuthoringIssue?.Code ?? string.Empty,
            SourceSha256 = selected.Captured?.SourceSha256 ?? string.Empty,
            CanonicalSha256 = selected.Captured?.CanonicalSha256 ?? string.Empty, RequestIssue = _requestIssue,
            ElectricalBaseOrigin = _inspection.ElectricalBaseOrigin, LegacyRecoveryApplicable = _inspection.LegacyRecoveryApplicable,
            CanRecover = _inspection.Recovery != null && !_recoveryOpened, RecoveryOpened = _recoveryOpened,
            RecoveryIssue = _inspection.RecoveryIssue?.Code ?? string.Empty,
        };
    }
}
