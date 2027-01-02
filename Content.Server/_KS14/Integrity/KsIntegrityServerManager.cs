using System.Text;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Integrity;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Integrity;

/// <summary>
///     What the receiver made of one report.
/// </summary>
public enum KsIntegrityReportVerdict : byte
{
    /// <summary>The answer to the open challenge.</summary>
    Accepted,

    /// <summary>A valid report nobody asked for.</summary>
    AcceptedUnsolicited,

    /// <summary>The feature is off, or the sender has no state here. Dropped.</summary>
    NotExpected,

    /// <summary>The policy leaves the sender alone: an admin. Dropped unread.</summary>
    Exempt,

    /// <summary>The client speaks another protocol version. Logged, and its challenge is dropped unjudged.</summary>
    VersionMismatch,

    /// <summary>The digest does not match the report. Dropped.</summary>
    BadDigest,

    /// <summary>The sequence number is not above the last one accepted. Dropped.</summary>
    RepeatedSequence,

    /// <summary>The nonce is of no open challenge. Dropped.</summary>
    UnknownNonce,
}

/// <summary>
///     How a challenge ended. Only the server can know.
/// </summary>
public enum KsIntegrityChallengeOutcome : byte
{
    /// <summary>A report covering every check asked for and its echo command both arrived.</summary>
    Answered,

    /// <summary>
    ///     Both arrived, but some of the checks asked for had not run since the client's last report. A slow or
    ///         loading client does this too: see <see cref="KsIntegrityRunHistory"/>.
    /// </summary>
    Incomplete,

    /// <summary>
    ///     A valid report arrived and the console command beside it never did: something on the client drops
    ///         outgoing commands.
    /// </summary>
    NoEcho,

    /// <summary>No report arrived in time.</summary>
    NoAnswer,
}

/// <summary>
///     Receives clients' integrity reports: challenges them, checks what comes back, and logs. It makes no
///         judgement and takes no action; those are <see cref="IKsIntegrityPolicy"/>'s.
/// </summary>
/// <remarks>
///     Everything in a report is client input. Counts are bounded by the message's reader, enum values are
///         checked before use, and detail strings are only ever logged, escaped.
/// </remarks>
public sealed partial class KsIntegrityServerManager
{
    /// <summary>
    ///     How long after connecting, or after the feature is turned on, a client gets its first challenge. Its copy of the replicated cvars has to
    ///         arrive first, or it would take the feature for off and stay silent.
    /// </summary>
    private static readonly TimeSpan FirstChallengeDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     How far either way the time to the next challenge varies, as a fraction of the interval.
    /// </summary>
    private const float IntervalJitter = 0.25f;

    /// <summary>
    ///     How many lines one client's reports may write to the log in <see cref="LogBudgetWindow"/>. Everything in
    ///         a report is client input, and a modified client can send as many as it likes, each with up to
    ///         <see cref="KsIntegrityProtocol.MaxFindings"/> findings: past this, they are still read, and not logged.
    ///         An unmodified client writes a line or two a challenge.
    /// </summary>
    private const int LogBudget = 40;

    private static readonly TimeSpan LogBudgetWindow = TimeSpan.FromMinutes(1);

    [Dependency] private IServerNetManager _netManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private IKsIntegrityPolicy _policy = default!;
    [Dependency] private IKsIntegrityTokenStore _tokenStore = default!;

    private sealed class OpenChallenge
    {
        public readonly byte[] Nonce;
        public readonly string NonceHex;
        public readonly TimeSpan ExpiresAt;

        /// <summary>
        ///     The checks a full answer covers.
        /// </summary>
        public readonly uint ExpectedMask;

        /// <summary>
        ///     Those of <see cref="ExpectedMask"/> the report left out.
        /// </summary>
        public uint MissingMask;

        public bool ReportReceived;
        public bool EchoReceived;

        public OpenChallenge(byte[] nonce, TimeSpan expiresAt, uint probeMask)
        {
            Nonce = nonce;
            NonceHex = Convert.ToHexString(nonce);
            ExpiresAt = expiresAt;
            ExpectedMask = probeMask & KsIntegrityRunHistory.ExpectedMask;
        }
    }

    private sealed class SessionState
    {
        public OpenChallenge? Challenge;
        public TimeSpan NextChallengeAt;

        /// <summary>
        ///     The sequence number of the last report accepted, or -1 before the first.
        /// </summary>
        public long LastSequence = -1;

        public readonly KsIntegrityRunHistory Runs = new();

        /// <summary>
        ///     The token this account held when the session began, which its first report should return. Null if
        ///         it held none, or once it has been compared.
        /// </summary>
        public byte[]? ExpectedToken;

        /// <summary>
        ///     Whether the next challenge should carry a new token.
        /// </summary>
        public bool IssueToken;

        /// <summary>
        ///     Log lines this client's reports may still write before <see cref="LogBudgetResetAt"/>, or -1 once it has
        ///         been told it has run out.
        /// </summary>
        public int LogBudgetLeft = LogBudget;

        public TimeSpan LogBudgetResetAt;
    }

    /// <summary>
    ///     A session is not an entity, and the lobby has no entity to put a component on, so this is the one
    ///         place the state lives off components. The disconnect handler is what keeps it from leaking.
    /// </summary>
    private readonly Dictionary<ICommonSession, SessionState> _sessions = new();
    private readonly List<ICommonSession> _sessionScratch = new();

    private ISawmill _sawmill = default!;
    private bool _enabled;
    private TimeSpan _challengeInterval;
    private TimeSpan _responseTimeout;

    /// <summary>
    ///     Raised for every report that passed the receiver's checks. For an admin surface to subscribe to.
    /// </summary>
    public event Action<ICommonSession, KsIntegrityReportMessage>? ReportReceived;

    /// <summary>
    ///     Raised when a challenge closes.
    /// </summary>
    public event Action<ICommonSession, KsIntegrityChallengeOutcome>? ChallengeClosed;

    public void Initialize()
    {
        _sawmill = _logManager.GetSawmill("ks.integrity");
        _policy.Initialize();

        _netManager.RegisterNetMessage<KsIntegrityChallengeMessage>();
        _netManager.RegisterNetMessage<KsIntegrityReportMessage>(OnReportMessage);
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;

        // The manager lives as long as the process, so nothing here is ever unsubscribed.
        _configurationManager.OnValueChanged(KsCCVars.IntegrityEnabled, OnEnabledChanged, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.IntegrityChallengeInterval,
            value => _challengeInterval = TimeSpan.FromSeconds(Math.Clamp(value, 1f, 86400f)),
            invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.IntegrityResponseTimeout, OnResponseTimeoutChanged, invokeImmediately: true);
    }

    private void OnEnabledChanged(bool value)
    {
        if (value && !_enabled)
        {
            // Sessions that were here first are long overdue, and their clients have yet to hear of the change.
            var earliest = _gameTiming.RealTime + FirstChallengeDelay;
            foreach (var state in _sessions.Values)
            {
                if (state.NextChallengeAt < earliest)
                    state.NextChallengeAt = earliest;
            }
        }

        _enabled = value;
    }

    private void OnResponseTimeoutChanged(float value)
    {
        _responseTimeout = TimeSpan.FromSeconds(Math.Clamp(value, 0f, 3600f));

        // Not clamped to it, as a test wants every challenge to go unanswered, but a server set below the time the
        //      client may take marks slow, honest clients as not answering.
        if (value < KsIntegrityProtocol.ChallengeDeadlineSeconds)
        {
            _sawmill.Warning("{CVar} is {Value} s, under the {Deadline} s a client may take to answer: slow clients will be logged as not answering.",
                KsCCVars.IntegrityResponseTimeout.Name,
                value,
                KsIntegrityProtocol.ChallengeDeadlineSeconds);
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        switch (args.NewStatus)
        {
            case SessionStatus.Connected:
                _sessions[args.Session] = NewState(args.Session, FirstChallengeDelay);
                break;

            case SessionStatus.Disconnected:
                _sessions.Remove(args.Session);
                break;
        }
    }

    private SessionState NewState(ICommonSession session, TimeSpan firstChallengeIn)
    {
        var state = new SessionState { NextChallengeAt = _gameTiming.RealTime + firstChallengeIn };

        // An account that holds a token should return it. One that holds none is issued one.
        if (_tokenStore.TryGetToken(session.UserId, out var token))
            state.ExpectedToken = token;
        else
            state.IssueToken = true;

        return state;
    }

    public void Update()
    {
        _policy.Update();

        if (_sessions.Count == 0)
            return;

        var now = _gameTiming.RealTime;

        // Closing a challenge calls out to the policy and to subscribers, which may do anything.
        _sessionScratch.Clear();
        _sessionScratch.AddRange(_sessions.Keys);

        foreach (var session in _sessionScratch)
        {
            if (!_sessions.TryGetValue(session, out var state))
                continue;

            if (state.Challenge is { } challenge)
            {
                if (now >= challenge.ExpiresAt)
                    CloseChallenge(session, state, challenge);

                continue;
            }

            if (_enabled && now >= state.NextChallengeAt && _policy.IsReady(session) && !_policy.IsExempt(session))
                SendChallenge(session, state);
        }
    }

    /// <summary>
    ///     Sends <paramref name="session"/> a challenge now, whatever the schedule says, unless one is open.
    /// </summary>
    /// <returns>
    ///     False if the feature is off, or the session is unknown here, exempt, or already has a challenge open.
    /// </returns>
    public bool ChallengeNow(ICommonSession session, uint probeMask = KsIntegrityProbes.AllMask)
    {
        if (!_enabled || !_sessions.TryGetValue(session, out var state) || state.Challenge != null || _policy.IsExempt(session))
            return false;

        SendChallenge(session, state, probeMask);
        return true;
    }

    /// <summary>
    ///     The nonce of <paramref name="session"/>'s open challenge. For tests, which have to answer one by hand.
    /// </summary>
    internal bool TryGetOpenChallengeNonce(ICommonSession session, out byte[] nonce)
    {
        if (_sessions.TryGetValue(session, out var state) && state.Challenge is { } challenge)
        {
            nonce = challenge.Nonce;
            return true;
        }

        nonce = Array.Empty<byte>();
        return false;
    }

    /// <summary>
    ///     Starts <paramref name="session"/>'s state over, as if it had just connected. For tests, which share
    ///         one connection between them.
    /// </summary>
    internal void ForgetSession(ICommonSession session)
    {
        if (!_sessions.ContainsKey(session))
            return;

        _sessions[session] = NewState(session, _challengeInterval);
        _policy.Forget(session);
    }

    private void SendChallenge(ICommonSession session, SessionState state, uint probeMask = KsIntegrityProbes.AllMask)
    {
        var now = _gameTiming.RealTime;

        var nonce = new byte[KsIntegrityProtocol.NonceBytes];
        _random.NextBytes(nonce);
        // All zeroes means "nobody asked" in a report.
        nonce[0] |= 1;

        var message = new KsIntegrityChallengeMessage
        {
            ProtocolVersion = KsIntegrityProtocol.Version,
            Nonce = nonce,
            ProbeMask = probeMask,
        };

        if (state.IssueToken)
        {
            state.IssueToken = false;
            var token = new byte[KsIntegrityProtocol.TokenBytes];
            _random.NextBytes(token);
            _tokenStore.SetToken(session.UserId, token);
            message.Token = token;
        }

        state.Challenge = new OpenChallenge(nonce, now + _responseTimeout, probeMask);

        var jitter = 1f + (_random.NextFloat() * 2f - 1f) * IntervalJitter;
        state.NextChallengeAt = now + _challengeInterval * (double)jitter;

        _netManager.ServerSendMessage(message, session.Channel);
    }

    private void CloseChallenge(ICommonSession session, SessionState state, OpenChallenge challenge)
    {
        state.Challenge = null;

        // Promoted, or the feature turned off, while the challenge was open: a client told it is off never answers.
        if (!_enabled || _policy.IsExempt(session))
            return;

        if (challenge.MissingMask != 0)
        {
            _sawmill.Info("{User} ({UserId}) sent an incomplete report. Missing: {Probes}",
                session.Name,
                session.UserId,
                DescribeMask(challenge.MissingMask));
        }

        KsIntegrityChallengeOutcome outcome;
        if (!challenge.ReportReceived)
        {
            outcome = KsIntegrityChallengeOutcome.NoAnswer;
            _sawmill.Warning("{User} ({UserId}) did not answer a challenge within {Timeout} s.",
                session.Name,
                session.UserId,
                _responseTimeout.TotalSeconds);
        }
        else if (!challenge.EchoReceived)
        {
            outcome = KsIntegrityChallengeOutcome.NoEcho;
            _sawmill.Warning("{User} ({UserId}) answered a challenge, and the console command sent beside the report never arrived.",
                session.Name,
                session.UserId);
        }
        else if (challenge.MissingMask != 0)
        {
            outcome = KsIntegrityChallengeOutcome.Incomplete;
        }
        else
        {
            outcome = KsIntegrityChallengeOutcome.Answered;
        }

        _policy.ChallengeClosed(session, outcome);
        ChallengeClosed?.Invoke(session, outcome);
    }

    private static string DescribeMask(uint probeMask)
    {
        var names = new List<string>();
        for (var i = 0; i < KsIntegrityProbes.Count; i++)
        {
            var probe = (KsIntegrityProbeId)i;
            if ((probeMask & KsIntegrityProbes.MaskOf(probe)) != 0)
                names.Add(probe.ToString());
        }

        return string.Join(", ", names);
    }

    /// <summary>
    ///     Records that <paramref name="session"/> sent the echo command with <paramref name="argument"/>.
    /// </summary>
    public void RecordEcho(ICommonSession session, string argument)
    {
        if (!_sessions.TryGetValue(session, out var state) || state.Challenge is not { } challenge)
            return;

        if (!string.Equals(argument, challenge.NonceHex, StringComparison.OrdinalIgnoreCase))
            return;

        challenge.EchoReceived = true;
        if (challenge.ReportReceived)
            CloseChallenge(session, state, challenge);
    }

    private void OnReportMessage(KsIntegrityReportMessage message)
    {
        if (!_playerManager.TryGetSessionByChannel(message.MsgChannel, out var session))
            return;

        HandleReport(session, message);
    }

    /// <summary>
    ///     Checks a report and, if it passes, logs it and hands it on. A report that fails changes no state.
    /// </summary>
    public KsIntegrityReportVerdict HandleReport(ICommonSession session, KsIntegrityReportMessage report)
    {
        if (!_enabled || !_sessions.TryGetValue(session, out var state))
            return KsIntegrityReportVerdict.NotExpected;

        if (_policy.IsExempt(session))
            return KsIntegrityReportVerdict.Exempt;

        var challenge = state.Challenge;
        var answersChallenge = challenge != null && SameBytes(report.Nonce, challenge.Nonce);

        if (report.ProtocolVersion != KsIntegrityProtocol.Version)
        {
            if (TakeLogBudget(session, state))
            {
                _sawmill.Warning("{User} ({UserId}) speaks integrity protocol version {Version}, not {Expected}.",
                    session.Name,
                    session.UserId,
                    report.ProtocolVersion,
                    KsIntegrityProtocol.Version);
            }

            // It answered, in the only way it could: neither silence nor a report to wait on an echo for.
            if (answersChallenge)
                state.Challenge = null;

            _policy.ReportRefused(session, KsIntegrityReportVerdict.VersionMismatch);
            return KsIntegrityReportVerdict.VersionMismatch;
        }

        if (!SameBytes(report.Digest, report.ComputeDigest()))
        {
            if (TakeLogBudget(session, state))
                _sawmill.Warning("{User} ({UserId}) sent a report whose digest does not match it. Dropped.", session.Name, session.UserId);

            _policy.ReportRefused(session, KsIntegrityReportVerdict.BadDigest);
            return KsIntegrityReportVerdict.BadDigest;
        }

        if (report.Sequence <= state.LastSequence)
        {
            if (TakeLogBudget(session, state))
            {
                _sawmill.Warning("{User} ({UserId}) sent a report with sequence {Sequence}, after {Last}. Dropped.",
                    session.Name,
                    session.UserId,
                    report.Sequence,
                    state.LastSequence);
            }

            return KsIntegrityReportVerdict.RepeatedSequence;
        }

        var unsolicited = report.IsUnsolicited;
        if (!unsolicited && (!answersChallenge || challenge!.ReportReceived))
        {
            if (TakeLogBudget(session, state))
                _sawmill.Warning("{User} ({UserId}) sent a report for a challenge that is not open. Dropped.", session.Name, session.UserId);

            return KsIntegrityReportVerdict.UnknownNonce;
        }

        state.LastSequence = report.Sequence;
        LogReport(session, state, report, unsolicited);
        var ranMask = state.Runs.Record(report.Runs);

        if (!unsolicited)
        {
            challenge!.ReportReceived = true;
            challenge.MissingMask = challenge.ExpectedMask & ~ranMask;
            CompareToken(session, state, report);
        }

        _policy.Evaluate(session, report);
        ReportReceived?.Invoke(session, report);

        if (!unsolicited && challenge!.EchoReceived && state.Challenge == challenge)
            CloseChallenge(session, state, challenge);

        return unsolicited ? KsIntegrityReportVerdict.AcceptedUnsolicited : KsIntegrityReportVerdict.Accepted;
    }

    /// <summary>
    ///     F3's verdict: an account that was issued a token and comes back without it has a user data directory
    ///         that does not keep what is written to it. Or a fresh install, which is why this only logs.
    /// </summary>
    private void CompareToken(ICommonSession session, SessionState state, KsIntegrityReportMessage report)
    {
        if (state.ExpectedToken is not { } expected)
            return;

        state.ExpectedToken = null;
        if (SameBytes(expected, report.StoredToken))
            return;

        _sawmill.Warning("{User} ({UserId}) was issued a persistence token in an earlier session and did not return it.",
            session.Name,
            session.UserId);

        // Whatever the reason, it has none now.
        state.IssueToken = true;
    }

    private void LogReport(ICommonSession session, SessionState state, KsIntegrityReportMessage report, bool unsolicited)
    {
        if (!TakeLogBudget(session, state))
            return;

        _sawmill.Info("{User} ({UserId}) sent report {Sequence} ({Kind}): {Findings} findings, {Runs} probe runs.",
            session.Name,
            session.UserId,
            report.Sequence,
            unsolicited ? "unasked" : "answer",
            report.Findings.Count,
            report.Runs.Count);

        foreach (var finding in report.Findings)
        {
            if (!TakeLogBudget(session, state))
                return;

            // Client input: an id or a severity this server does not know is its own event, never cast and used.
            if (!KsIntegrityProbes.IsDefined((byte)finding.Probe) || !KsIntegrityProbes.IsDefined(finding.Severity))
            {
                _sawmill.Warning("{User} ({UserId}) reported a finding with unknown probe {Probe} or severity {Severity}.",
                    session.Name,
                    session.UserId,
                    (byte)finding.Probe,
                    (byte)finding.Severity);
                continue;
            }

            var text = "{User} ({UserId}) finding: {Severity} {Probe} {Code} x{Count} [{Detail}]";
            var detail = Escape(finding.Detail);
            if (finding.Severity == KsIntegritySeverity.Info)
                _sawmill.Debug(text, session.Name, session.UserId, finding.Severity, finding.Probe, (ushort)finding.Code, finding.Count, detail);
            else
                _sawmill.Warning(text, session.Name, session.UserId, finding.Severity, finding.Probe, (ushort)finding.Code, finding.Count, detail);
        }
    }

    /// <summary>
    ///     Whether a line about <paramref name="session"/>'s reports may be logged, and takes it from its budget. The
    ///         first line refused in a window is replaced by one saying so.
    /// </summary>
    private bool TakeLogBudget(ICommonSession session, SessionState state)
    {
        var now = _gameTiming.RealTime;
        if (now >= state.LogBudgetResetAt)
        {
            state.LogBudgetResetAt = now + LogBudgetWindow;
            state.LogBudgetLeft = LogBudget;
        }

        if (state.LogBudgetLeft > 0)
        {
            state.LogBudgetLeft--;
            return true;
        }

        if (state.LogBudgetLeft == 0)
        {
            state.LogBudgetLeft = -1;
            _sawmill.Warning("{User} ({UserId}) sent more report lines than the log takes in {Window} s. The rest are read and not logged.",
                session.Name,
                session.UserId,
                LogBudgetWindow.TotalSeconds);
        }

        return false;
    }

    /// <summary>
    ///     <paramref name="text"/> with everything but plain printable ASCII written as an escape, so that a
    ///         client cannot forge log lines or smuggle markup through one.
    /// </summary>
    public static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character >= ' ' && character <= '~' && character != '\\' && character != '{' && character != '}' && character != '[' && character != ']')
                builder.Append(character);
            else
                builder.Append("\\u").Append(((int)character).ToString("x4"));
        }

        return builder.ToString();
    }

    private static bool SameBytes(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
            return false;

        var difference = 0;
        for (var i = 0; i < left.Length; i++)
            difference |= left[i] ^ right[i];

        return difference == 0;
    }
}
