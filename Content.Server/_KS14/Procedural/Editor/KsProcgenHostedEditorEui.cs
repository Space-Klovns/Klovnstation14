using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Content.Shared.Administration;
using Content.Shared.Eui;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenHostedEditorEui : BaseEui
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IEntityManager _entities = default!;
    private readonly EntityUid _grid;
    private readonly string _hostKey;
    private readonly Guid _viewId = Guid.NewGuid();
    private Guid _acknowledgedOperation;
    private int _revision;
    private bool _closed;
    private bool _busy;
    private bool _operating;
    private ulong _paintHash;
    private bool _areaListTruncated;
    private KsProcgenHostedEditorPhase _phase;
    private string? _issue;
    private KsProcgenHostedEditorArea[] _areas = [];
    private readonly List<KsProcgenHostedEditorAttempt> _attempts = new();
    private KsProcgenHostedEditorReport? _report;
    private KsProcgenHostedEditorPowerReport? _powerReport;
    private KsProcgenHostedEditorGasReport? _gasReport;

    internal KsProcgenHostedEditorEui(EntityUid grid, string hostKey)
    {
        IoCManager.InjectDependencies(this);
        _grid = grid;
        _hostKey = hostKey;
    }

    public override void Opened()
    {
        base.Opened();
        _admins.OnPermsChanged += OnPermissionChanged;
        if (_admins.HasAdminFlag(Player, AdminFlags.Mapping))
            RefreshAreas();
        else
            Fail("HostedJobPermissionRequired");
        StateDirty();
    }

    public override void Closed()
    {
        if (_closed)
            return;
        _closed = true;
        _admins.OnPermsChanged -= OnPermissionChanged;
        _entities.System<KsProcgenHostedJobSystem>().Abandon(Player, this);
        base.Closed();
    }

    private void OnPermissionChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_admins.HasAdminFlag(Player, AdminFlags.Mapping))
            Close();
    }

    public override void HandleMessage(EuiMessageBase message)
    {
        if (_closed)
            return;
        if (message is CloseEuiMessage)
        {
            base.HandleMessage(message);
            return;
        }
        if (!_admins.HasAdminFlag(Player, AdminFlags.Mapping))
        {
            Close();
            return;
        }
        if (message is not KsProcgenHostedEditorRequest request)
            return;
        if (request.OperationId != Guid.Empty && request.OperationId == _acknowledgedOperation)
        {
            StateDirty();
            return;
        }
        _acknowledgedOperation = request.OperationId;
        if (request.ViewId != _viewId || request.OperationId == Guid.Empty ||
            request.ExpectedRevision != _revision || _revision >= int.MaxValue - 1)
        {
            _issue = "HostedEditorRevisionConflict";
            StateDirty();
            return;
        }

        _revision++;
        _issue = null;
        switch (request.Action)
        {
            case KsProcgenHostedEditorAction.Refresh when !_busy:
                RefreshAreas();
                break;
            case KsProcgenHostedEditorAction.Stage or KsProcgenHostedEditorAction.Operate or KsProcgenHostedEditorAction.ObserveGas when !_busy:
                Start(request);
                break;
            case KsProcgenHostedEditorAction.Cancel when _busy:
                _phase = KsProcgenHostedEditorPhase.Cancelling;
                if (!_entities.System<KsProcgenHostedJobSystem>().Cancel(Player, this))
                    Fail("HostedJobMissing");
                break;
            default:
                _issue = "HostedEditorActionUnavailable";
                break;
        }
        StateDirty();
    }

    private void RefreshAreas()
    {
        _attempts.Clear();
        _report = null;
        _powerReport = null;
        _gasReport = null;
        _areas = [];
        _areaListTruncated = false;
        _paintHash = 0;
        _phase = KsProcgenHostedEditorPhase.Idle;
        if (_entities.System<KsProcgenPreviewOperationSystem>().Active)
        {
            Fail("SceneOperationActive");
            return;
        }

        var source = _entities.System<KsProcgenAreaSnapshotSystem>().Snapshot(_grid, _hostKey);
        if (source.Status is not (KsProcgenStatus.Success or KsProcgenStatus.NoOp))
        {
            Fail(source.Issue?.Code ?? "HostCheckInvalidPaint");
            return;
        }
        const int maximumAreas = 128;
        var areas = source.Blobs.Where(area => area.Entrances.Count != 0).Take(maximumAreas + 1).ToArray();
        _areaListTruncated = areas.Length > maximumAreas;
        _areas = areas.Take(maximumAreas).Select(area => new KsProcgenHostedEditorArea(area.Id, area.Cells.Count, area.Entrances.Count)).ToArray();
        _paintHash = source.SnapshotHash;
    }

    private void Start(KsProcgenHostedEditorRequest request)
    {
        _attempts.Clear();
        _report = null;
        _powerReport = null;
        _gasReport = null;
        if (request.BlobId is not { Length: > 0 and <= 128 } id || !_areas.Any(area => area.Id == id))
        {
            Fail("HostCheckEntranceBlobRequired");
            return;
        }
        if (_entities.System<KsProcgenPreviewOperationSystem>().Active)
        {
            Fail("SceneOperationActive");
            return;
        }
        _operating = request.Action is KsProcgenHostedEditorAction.Operate or KsProcgenHostedEditorAction.ObserveGas;
        EntityUid? source = null;
        if (request.Action == KsProcgenHostedEditorAction.Operate && (request.PowerSource is not { } netSource ||
            !_entities.TryGetEntity(netSource, out source) || source == null))
        {
            Fail("HostedPowerTrialSourceNotFound");
            return;
        }

        EntityUid? actor = null;
        if (!_operating && request.Actor is { } netActor && (!_entities.TryGetEntity(netActor, out actor) || actor == null))
        {
            Fail("HostCheckActorNotFound");
            return;
        }

        var paint = _entities.System<KsProcgenAreaSnapshotSystem>().Snapshot(_grid, _hostKey);
        if (paint.Status != KsProcgenStatus.Success || paint.SnapshotHash != _paintHash ||
            paint.Blobs.SingleOrDefault(blob => blob.Id == id) is not { } selected)
        {
            Fail("HostDraftPaintDrift");
            return;
        }
        var hosts = _entities.System<KsProcgenHostSnapshotSystem>();
        if (!hosts.TryCapture(_grid, selected.CreateRequest(request.Seed), out var host, out var issue) ||
            !hosts.TryCaptureGridImage(host!, out var image, out issue))
        {
            Fail(issue?.Code ?? "HostedJobFailure");
            return;
        }
        var jobs = _entities.System<KsProcgenHostedJobSystem>();
        var queued = _operating
            ? jobs.TryStartOperation(Player, selected, request.Seed, host!, image!, _hostKey, _paintHash, source,
                ReportStep, ReportOperating, ReportPower, out issue, owner: this)
            : jobs.TryStart(Player, selected, request.Seed, host!, image!, _hostKey, _paintHash, actor,
                ReportStep, out issue, owner: this);
        if (!queued)
        {
            Fail(issue?.Code ?? "HostedJobFailure");
            return;
        }
        _busy = true;
        _phase = KsProcgenHostedEditorPhase.Queued;
    }

    private void ReportStep(KsProcgenHostedSearchStep step)
    {
        if (_closed)
            return;
        if (step.Attempt is { } attempt)
            _attempts.Add(new(attempt.CandidateOrdinal + 1, attempt.IssueCode, attempt.Allocations));
        if (step.Result is not { } result)
        {
            if (_phase != KsProcgenHostedEditorPhase.Cancelling)
                _phase = KsProcgenHostedEditorPhase.Checking;
        }
        else if (result.Issue != null || result.Observations is not { } observations || result.Draft is not { } draft)
            Finish(result.Issue?.Code ?? "HostedJobFailure", KsProcgenHostedEditorPhase.Staged);
        else
        {
            _report = new(observations.Identity.Fingerprint(), observations.Identity.Configuration, draft.Rooms,
                observations.Access.Ports, observations.Atmosphere.VerifiedMixtureCells, observations.Electrical?.Networks,
                observations.Lighting?.LitCells, observations.ActorAccess?.ObservedNetworks, observations.Access.IssueCode,
                observations.Atmosphere.IssueCode, observations.Electrical?.IssueCode, observations.Lighting?.IssueCode,
                observations.ActorAccess?.Reason);
            if (!_operating)
                Finish(null, KsProcgenHostedEditorPhase.Staged);
        }
        StateDirty();
    }

    private void ReportOperating()
    {
        if (_closed)
            return;
        _phase = KsProcgenHostedEditorPhase.Operating;
        StateDirty();
    }

    private void ReportPower(KsProcgenHostedPowerResult result)
    {
        if (_closed)
            return;
        if (result is { Identity: { } identity, Observation: { } trial, IssueCode: null })
        {
            var lighting = result.Lighting;
            _powerReport = new(identity.Fingerprint(), trial.Samples, trial.Deliveries.Count,
                result.LoadsMet, result.SourceBackedLoads, lighting?.Latest is not { } light ? null :
                    new(light.Cells, light.LitCells, light.Rooms, light.RoomsMeetingTarget, light.PoweredFixtureCount,
                        light.EmittingPoweredFixtures, lighting.IssueCode, light.RoomCoverage.ToArray(),
                        lighting.Samples, lighting.SamplesMeetingTargets),
                result.Doors?.Select(door => new KsProcgenHostedEditorDoorReport(door.Threshold.X, door.Threshold.Y,
                    door.Ticks, door.IssueCode, door.PortId)).ToArray(),
                result.Gas is { } gas ? new(gas.RequiredTicks, gas.ObservedTicks, gas.Cycles, gas.IssueCode,
                    Domains: gas.Domains?.ToArray()) : null);
            Finish(null, KsProcgenHostedEditorPhase.Operated);
        }
        else if (result is { Identity: { GasOnly: true } gasIdentity, Gas: { } gasOnly, IssueCode: null })
        {
            _gasReport = new(gasOnly.RequiredTicks, gasOnly.ObservedTicks, gasOnly.Cycles, gasOnly.IssueCode,
                gasIdentity.Fingerprint(), gasOnly.Domains?.ToArray());
            Finish(null, KsProcgenHostedEditorPhase.Operated);
        }
        else
            Finish(result.IssueCode ?? "HostedPowerTrialObservationUnavailable", KsProcgenHostedEditorPhase.Operated);
        StateDirty();
    }

    private void Finish(string? issue, KsProcgenHostedEditorPhase completed)
    {
        _busy = false;
        _revision++;
        _issue = issue;
        _phase = issue switch
        {
            null => completed,
            "HostRoundTripCancelled" or "HostedJobRestarted" or "HostedPowerTrialCancelled" or "HostedPowerTrialRestarted" =>
                KsProcgenHostedEditorPhase.Cancelled,
            _ => KsProcgenHostedEditorPhase.Failed,
        };
    }

    private void Fail(string code)
    {
        _busy = false;
        _issue = code;
        _phase = KsProcgenHostedEditorPhase.Failed;
    }

    public override EuiStateBase GetNewState() => new KsProcgenHostedEditorState
    {
        ViewId = _viewId,
        AcknowledgedOperation = _acknowledgedOperation,
        Revision = _revision,
        HostKey = _hostKey,
        AreaListTruncated = _areaListTruncated,
        Phase = _phase,
        Issue = _issue,
        Areas = _areas,
        Attempts = _attempts.ToArray(),
        Report = _report,
        PowerReport = _powerReport,
        GasReport = _gasReport,
    };
}
