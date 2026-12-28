using Content.Shared._KS14.Integrity;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     Collects what the probes see between two reports, merges repeats, and builds the report.
/// </summary>
internal sealed class KsIntegrityReporter
{
    /// <summary>
    ///     Distinct findings kept between two reports. Past it, <see cref="KsIntegritySeverity.Info"/> findings are
    ///         dropped first: a client that sees this many different things has said enough.
    /// </summary>
    private const int MaxPendingFindings = 256;

    private readonly record struct FindingKey(KsIntegrityProbeId Probe, KsIntegrityFindingCode Code, string Detail);

    private sealed class Pending
    {
        public KsIntegritySeverity Severity;
        public uint Count;
        public string Detail = string.Empty;
    }

    private readonly Dictionary<FindingKey, Pending> _pending = new();

    /// <summary>
    ///     Definitive findings already sent over this connection, so that only a new one prompts a report nobody
    ///         asked for.
    /// </summary>
    private readonly HashSet<FindingKey> _sentDefinitive = new();

    private readonly uint[] _runCounts = new uint[KsIntegrityProbes.Count];
    private readonly uint[] _lastDurationsMicroseconds = new uint[KsIntegrityProbes.Count];
    private uint _nextSequence;

    /// <summary>
    ///     Whether a definitive finding has been made that no report over this connection has carried.
    /// </summary>
    public bool HasUnsentDefinitive { get; private set; }

    /// <summary>
    ///     Records one sighting.
    /// </summary>
    /// <param name="replaceDetail">
    ///     True for a measurement, where only the latest value matters: the finding is then one per probe and
    ///         code, whatever its detail.
    /// </param>
    public void Add(
        KsIntegrityProbeId probe,
        KsIntegrityFindingCode code,
        KsIntegritySeverity severity,
        string? detail,
        bool replaceDetail = false)
    {
        var trimmed = KsIntegrityFinding.TrimDetail(detail);
        var key = new FindingKey(probe, code, replaceDetail ? string.Empty : trimmed);

        if (!_pending.TryGetValue(key, out var pending))
        {
            if (_pending.Count >= MaxPendingFindings && severity == KsIntegritySeverity.Info)
                return;

            pending = new Pending();
            _pending[key] = pending;
        }

        pending.Count++;
        pending.Detail = trimmed;
        if (severity > pending.Severity)
            pending.Severity = severity;

        if (severity == KsIntegritySeverity.Definitive && !_sentDefinitive.Contains(key))
            HasUnsentDefinitive = true;
    }

    public void RecordRun(KsIntegrityProbeId probe, uint durationMicroseconds)
    {
        var index = (int)probe;
        if (index >= _runCounts.Length)
            return;

        _runCounts[index]++;
        _lastDurationsMicroseconds[index] = durationMicroseconds;
    }

    public uint RunCount(KsIntegrityProbeId probe)
    {
        var index = (int)probe;
        return index < _runCounts.Length ? _runCounts[index] : 0u;
    }

    /// <summary>
    ///     Every finding not yet reported, most severe first. For tests and for building a report.
    /// </summary>
    public List<KsIntegrityFinding> PendingFindings()
    {
        var findings = new List<KsIntegrityFinding>(_pending.Count);
        foreach (var (key, pending) in _pending)
            findings.Add(new KsIntegrityFinding(key.Probe, key.Code, pending.Severity, pending.Count, pending.Detail));

        findings.Sort(static (left, right) =>
        {
            var bySeverity = ((byte)right.Severity).CompareTo((byte)left.Severity);
            return bySeverity != 0 ? bySeverity : ((byte)left.Probe).CompareTo((byte)right.Probe);
        });

        return findings;
    }

    /// <summary>
    ///     Builds the next report and forgets the findings it carries.
    /// </summary>
    /// <param name="nonce">The challenge's nonce, or null for a report nobody asked for.</param>
    /// <param name="storedToken">The persistence token found in user data, or empty.</param>
    public KsIntegrityReportMessage BuildReport(byte[]? nonce, byte[] storedToken)
    {
        var report = new KsIntegrityReportMessage
        {
            ProtocolVersion = KsIntegrityProtocol.Version,
            Nonce = nonce ?? new byte[KsIntegrityProtocol.NonceBytes],
            Sequence = _nextSequence++,
            StoredToken = storedToken,
        };

        for (var i = 0; i < KsIntegrityProbes.Count; i++)
            report.Runs.Add(new KsIntegrityProbeRun((KsIntegrityProbeId)i, _runCounts[i], _lastDurationsMicroseconds[i]));

        var findings = PendingFindings();
        if (findings.Count > KsIntegrityProtocol.MaxFindings)
            findings.RemoveRange(KsIntegrityProtocol.MaxFindings, findings.Count - KsIntegrityProtocol.MaxFindings);

        foreach (var finding in findings)
        {
            report.Findings.Add(finding);

            var key = new FindingKey(finding.Probe, finding.Code, finding.Detail);
            _pending.Remove(key);
            // A replaced-detail finding is keyed without its detail.
            _pending.Remove(key with { Detail = string.Empty });

            if (finding.Severity == KsIntegritySeverity.Definitive)
                _sentDefinitive.Add(key);
        }

        HasUnsentDefinitive = false;
        foreach (var (key, pending) in _pending)
        {
            if (pending.Severity == KsIntegritySeverity.Definitive && !_sentDefinitive.Contains(key))
                HasUnsentDefinitive = true;
        }

        report.Digest = report.ComputeDigest();
        return report;
    }

    /// <summary>
    ///     A report that says only which protocol version this client speaks, for a challenge in one it does not.
    /// </summary>
    public KsIntegrityReportMessage BuildVersionMismatchReport(byte[] nonce)
    {
        var report = new KsIntegrityReportMessage
        {
            ProtocolVersion = KsIntegrityProtocol.Version,
            Nonce = nonce.Length == KsIntegrityProtocol.NonceBytes ? nonce : new byte[KsIntegrityProtocol.NonceBytes],
            Sequence = _nextSequence++,
        };

        report.Digest = report.ComputeDigest();
        return report;
    }

    /// <summary>
    ///     Starts a new connection: sequence numbers, run counts and what the server has been told start over.
    ///         Findings not yet sent are kept for the next report.
    /// </summary>
    public void ResetConnection()
    {
        _nextSequence = 0;
        Array.Clear(_runCounts);
        _sentDefinitive.Clear();

        HasUnsentDefinitive = false;
        foreach (var pending in _pending.Values)
        {
            if (pending.Severity == KsIntegritySeverity.Definitive)
                HasUnsentDefinitive = true;
        }
    }
}
