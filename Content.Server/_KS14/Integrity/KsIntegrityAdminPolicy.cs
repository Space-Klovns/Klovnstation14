using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Integrity;
using Content.Shared.Chat;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     Keeps a verdict on each account and tells the admins when it gets worse. It never acts on a player: that is
///         left to the admins.
/// </summary>
/// <remarks>
///     A verdict of <see cref="KsIntegrityStatus.Suspicious"/> or worse outlives the connection, so that
///         reconnecting does not clear it. It is forgotten when the server restarts.
/// </remarks>
internal sealed partial class KsIntegrityAdminPolicy : IKsIntegrityPolicy
{
    /// <summary>
    ///     How many challenges in a row may go unanswered before admins are told. One is a lag spike.
    /// </summary>
    public const int UnansweredLimit = 2;

    /// <summary>
    ///     How long after a player enters the game their admin rank is taken as known. It is loaded from the
    ///         database, and nothing says when that finished for somebody who turned out not to be an admin.
    /// </summary>
    private static readonly TimeSpan AdminLoadTime = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private ILogManager _logManager = default!;

    private sealed class PlayerRecord
    {
        /// <summary>The worst thing found, or <see cref="KsIntegrityStatus.Pending"/>.</summary>
        public KsIntegrityStatus Worst = KsIntegrityStatus.Pending;

        public bool Answered;
        public int Unanswered;

        /// <summary>
        ///     Reports since the last full one that left checks out. Kept apart from <see cref="Worst"/> and
        ///         <see cref="Evidence"/>, as a slow client sends them too: it is evidence of nothing.
        /// </summary>
        public int Incomplete;

        /// <summary>Whether admins have been told of this run of <see cref="Incomplete"/> reports.</summary>
        public bool IncompleteAnnounced;

        /// <summary>Everything found, once each. Bounded, as it is made only of values this server knows.</summary>
        public readonly SortedSet<string> Evidence = new();

        /// <summary>
        ///     What admins have been told of since the player connected. A player who comes back still cheating is
        ///         announced again, to whoever is on by then.
        /// </summary>
        public readonly HashSet<string> Announced = new();

        /// <summary>What has been found and not yet told to the admins.</summary>
        public readonly List<string> PendingEvidence = new();
        public KsIntegrityStatus PendingSeverity;

        public TimeSpan? InGameSince;
        public KsIntegrityStatus? LastStatus;
    }

    private readonly Dictionary<NetUserId, PlayerRecord> _records = new();
    private readonly List<ICommonSession> _sessionScratch = new();

    private ISawmill _sawmill = default!;
    private bool _enabled;
    private bool _exemptAdmins;
    private int _incompleteLimit;
    private TimeSpan _nextUpdate;

    public event Action<ICommonSession>? StatusChanged;

    public void Initialize()
    {
        _sawmill = _logManager.GetSawmill("ks.integrity");
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;

        // The policy lives as long as the process, so nothing here is ever unsubscribed.
        _configurationManager.OnValueChanged(KsCCVars.IntegrityEnabled, value => _enabled = value, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.IntegrityExemptAdmins, value => _exemptAdmins = value, invokeImmediately: true);
        // At least two, as one short report is never news.
        _configurationManager.OnValueChanged(KsCCVars.IntegrityIncompleteLimit, value => _incompleteLimit = Math.Max(value, 2), invokeImmediately: true);
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        switch (args.NewStatus)
        {
            case SessionStatus.InGame:
                EnsureRecord(args.Session.UserId).InGameSince = _gameTiming.RealTime;
                break;

            case SessionStatus.Disconnected:
                if (!_records.TryGetValue(args.Session.UserId, out var record))
                    break;

                AnnounceBeforeLeaving(args.Session, record);
                record.InGameSince = null;
                record.Answered = false;
                record.Unanswered = 0;
                record.Incomplete = 0;
                record.IncompleteAnnounced = false;
                record.Announced.Clear();
                if (record.Worst < KsIntegrityStatus.Suspicious)
                    _records.Remove(args.Session.UserId);
                break;
        }
    }

    /// <summary>
    ///     Alerts are held for up to a second, and until the admin rank is known. Whoever leaves meanwhile is still told of, or
    ///         logged if it was not known yet whether to.
    /// </summary>
    private void AnnounceBeforeLeaving(ICommonSession session, PlayerRecord record)
    {
        if (record.PendingEvidence.Count == 0)
            return;

        // The last status too, as the admin manager may already have let go of the session.
        var exempt = record.LastStatus == KsIntegrityStatus.Exempt || IsExempt(session);
        if (IsReady(session) && !exempt)
        {
            SendAlert(session, record.PendingSeverity, record.PendingEvidence);
            record.PendingEvidence.Clear();
            record.PendingSeverity = default;
            return;
        }

        _sawmill.Warning("{User} ({UserId}) left before admins could be told of: {Evidence}",
            session.Name,
            session.UserId,
            string.Join(", ", record.PendingEvidence));
    }

    private PlayerRecord EnsureRecord(NetUserId userId)
    {
        if (!_records.TryGetValue(userId, out var record))
            _records[userId] = record = new PlayerRecord();

        return record;
    }

    public bool IsExempt(ICommonSession session)
    {
        return _exemptAdmins && _adminManager.GetAdminData(session, includeDeAdmin: true) != null;
    }

    public bool IsReady(ICommonSession session)
    {
        return _records.TryGetValue(session.UserId, out var record)
               && record.InGameSince is { } inGameSince
               && _gameTiming.RealTime >= inGameSince + AdminLoadTime;
    }

    public KsIntegrityStatus GetStatus(NetUserId userId)
    {
        if (!_enabled)
            return KsIntegrityStatus.Disabled;

        if (_playerManager.TryGetSessionById(userId, out var session) && IsExempt(session))
            return KsIntegrityStatus.Exempt;

        if (!_records.TryGetValue(userId, out var record))
            return KsIntegrityStatus.Pending;

        if (record.Worst >= KsIntegrityStatus.Suspicious)
            return record.Worst;

        if (record.Unanswered >= UnansweredLimit)
            return KsIntegrityStatus.NoResponse;

        if (record.Incomplete > 0)
            return KsIntegrityStatus.Incomplete;

        return record.Answered ? KsIntegrityStatus.Clean : KsIntegrityStatus.Pending;
    }

    public string GetEvidence(NetUserId userId)
    {
        return _records.TryGetValue(userId, out var record) ? string.Join(", ", record.Evidence) : string.Empty;
    }

    public void Evaluate(ICommonSession session, KsIntegrityReportMessage report)
    {
        foreach (var finding in report.Findings)
        {
            // Client input: only values this server knows may become evidence, which also bounds how much there is.
            if (!KsIntegrityProbes.IsDefined((byte)finding.Probe) || !Enum.IsDefined(finding.Code))
                continue;

            switch (finding.Severity)
            {
                case KsIntegritySeverity.Definitive:
                    AddEvidence(session, KsIntegrityStatus.Flagged, $"{finding.Probe}/{finding.Code}");
                    break;

                case KsIntegritySeverity.Suspicious:
                    AddEvidence(session, KsIntegrityStatus.Suspicious, $"{finding.Probe}/{finding.Code}");
                    break;
            }
        }
    }

    public void ChallengeClosed(ICommonSession session, KsIntegrityChallengeOutcome outcome)
    {
        var record = EnsureRecord(session.UserId);
        if (outcome == KsIntegrityChallengeOutcome.NoAnswer)
        {
            // Once per silence, not once per challenge of it.
            if (++record.Unanswered == UnansweredLimit)
                Queue(record, KsIntegrityStatus.NoResponse, nameof(KsIntegrityChallengeOutcome.NoAnswer));

            return;
        }

        record.Unanswered = 0;
        record.Answered = true;
        switch (outcome)
        {
            // Only a full report clears it: silence in between says nothing about the checks.
            case KsIntegrityChallengeOutcome.Answered:
                record.Incomplete = 0;
                record.IncompleteAnnounced = false;
                break;

            case KsIntegrityChallengeOutcome.Incomplete:
                // Once per run of them, not once per report. And never of a client already told on for worse: the alert says
                //      that this is no evidence.
                if (++record.Incomplete >= _incompleteLimit && !record.IncompleteAnnounced && record.Worst < KsIntegrityStatus.Suspicious)
                {
                    record.IncompleteAnnounced = true;
                    Queue(record, KsIntegrityStatus.Incomplete, nameof(KsIntegrityChallengeOutcome.Incomplete));
                }

                break;

            case KsIntegrityChallengeOutcome.NoEcho:
                AddEvidence(session, KsIntegrityStatus.Suspicious, nameof(KsIntegrityChallengeOutcome.NoEcho));
                break;
        }
    }

    public void ReportRefused(ICommonSession session, KsIntegrityReportVerdict verdict)
    {
        // Every client runs this server's own content, so neither can come of an old client or a bad connection.
        if (verdict is KsIntegrityReportVerdict.BadDigest or KsIntegrityReportVerdict.VersionMismatch)
            AddEvidence(session, KsIntegrityStatus.Suspicious, verdict.ToString());
    }

    private void AddEvidence(ICommonSession session, KsIntegrityStatus severity, string evidence)
    {
        var record = EnsureRecord(session.UserId);
        if (severity > record.Worst)
            record.Worst = severity;

        // It is evidence of nothing, so it has no place in an alert that lists evidence.
        record.PendingEvidence.Remove(nameof(KsIntegrityChallengeOutcome.Incomplete));

        record.Evidence.Add(evidence);
        if (record.Announced.Add(evidence))
            Queue(record, severity, evidence);
    }

    private static void Queue(PlayerRecord record, KsIntegrityStatus severity, string evidence)
    {
        if (!record.PendingEvidence.Contains(evidence))
            record.PendingEvidence.Add(evidence);

        if (severity > record.PendingSeverity)
            record.PendingSeverity = severity;
    }

    /// <remarks>
    ///     Polled, not raised by what changes a status: an admin who joins de-adminned raises no event, and alerts
    ///         have to wait for the admin rank to load anyway.
    /// </remarks>
    public void Update()
    {
        if (_gameTiming.RealTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.RealTime + UpdateInterval;

        _sessionScratch.Clear();
        _sessionScratch.AddRange(_playerManager.Sessions);
        foreach (var session in _sessionScratch)
        {
            if (session.Status != SessionStatus.InGame)
                continue;

            var record = EnsureRecord(session.UserId);
            var changed = false;
            if (IsExempt(session))
            {
                // Also drops what was found before the rank loaded, or before a promotion. Only when there is
                //      something to drop: this runs every second for every admin.
                if (HoldsAnything(record))
                    record = Forget(session);
            }
            else if (record.PendingEvidence.Count > 0 && IsReady(session))
            {
                SendAlert(session, record.PendingSeverity, record.PendingEvidence);
                record.PendingEvidence.Clear();
                record.PendingSeverity = default;
                changed = true; // the evidence, if not the status
            }

            var status = GetStatus(session.UserId);
            if (record.LastStatus == status && !changed)
                continue;

            record.LastStatus = status;
            StatusChanged?.Invoke(session);
        }
    }

    private static bool HoldsAnything(PlayerRecord record)
    {
        return record.Worst != KsIntegrityStatus.Pending
               || record.Answered
               || record.Unanswered > 0
               || record.Incomplete > 0
               || record.Evidence.Count > 0
               || record.Announced.Count > 0
               || record.PendingEvidence.Count > 0;
    }

    void IKsIntegrityPolicy.Forget(ICommonSession session)
    {
        Forget(session);
    }

    private PlayerRecord Forget(ICommonSession session)
    {
        var old = EnsureRecord(session.UserId);
        return _records[session.UserId] = new PlayerRecord
        {
            InGameSince = old.InGameSince,
            LastStatus = old.LastStatus,
        };
    }

    private void SendAlert(ICommonSession session, KsIntegrityStatus severity, List<string> evidence)
    {
        var flagged = severity == KsIntegrityStatus.Flagged;
        LocId messageId = severity switch
        {
            KsIntegrityStatus.Flagged => "ks-integrity-alert-flagged",
            KsIntegrityStatus.Suspicious => "ks-integrity-alert-suspicious",
            KsIntegrityStatus.Incomplete => "ks-integrity-alert-incomplete",
            _ => "ks-integrity-alert-no-response",
        };

        var message = Loc.GetString(messageId, ("player", session.Name), ("evidence", string.Join(", ", evidence)));
        var wrappedMessage = Loc.GetString("ks-integrity-alert-wrap", ("message", FormattedMessage.EscapeText(message)));

        var colorCVar = flagged ? KsCCVars.IntegrityAlertFlaggedColor : KsCCVars.IntegrityAlertSuspiciousColor;
        if (!Color.TryFromHex(_configurationManager.GetCVar(colorCVar), out var color))
            color = Color.FromHex(colorCVar.DefaultValue);

        var sound = _configurationManager.GetCVar(flagged ? KsCCVars.IntegrityAlertFlaggedSound : KsCCVars.IntegrityAlertSuspiciousSound);

        _sawmill.Warning("Alerting admins: {Message}", message);
        _chatManager.ChatMessageToMany(ChatChannel.AdminAlert,
            message,
            wrappedMessage,
            source: default,
            hideChat: false,
            recordReplay: true,
            _adminManager.ActiveAdmins
                .Where(admin => admin.Status != SessionStatus.Disconnected) // the player may be one, on the way out
                .Select(admin => admin.Channel),
            colorOverride: color,
            audioPath: string.IsNullOrWhiteSpace(sound) ? null : sound,
            audioVolume: _configurationManager.GetCVar(KsCCVars.IntegrityAlertVolume));
    }
}
