using Content.Client._KS14.Integrity.Probes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Integrity;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Reflection;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     Checks this client for tampering and reports what it sees to the server. It detects a patched client by
///         the side effects of patching, because the content sandbox denies every direct way of looking for a
///         patcher.
/// </summary>
/// <remarks>
///     A manager, not an entity system: the exchange starts in the lobby, before any entity system exists.
///     <para/>
///     The client collects evidence and the server decides. Nothing here acts on a finding, and nothing here can
///         be proof of an unmodified client: a patcher runs first and with full trust, and can rewrite this class
///         like any other.
/// </remarks>
internal sealed partial class KsIntegrityManager
{
    /// <summary>
    ///     How long the probes a challenge asks for may take before the report is sent without the rest.
    /// </summary>
    private static readonly TimeSpan ChallengeDeadline = TimeSpan.FromSeconds(KsIntegrityProtocol.ChallengeDeadlineSeconds);

    /// <summary>
    ///     The shortest time between two reports nobody asked for.
    /// </summary>
    private static readonly TimeSpan UnsolicitedReportInterval = TimeSpan.FromSeconds(10);

    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IReflectionManager _reflectionManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IDependencyCollection _dependencyCollection = default!;

    private readonly KsIntegrityCanaryCounters _canaries = new();
    private KsIntegrityProbeContext _context = default!;
    private KsIntegrityScheduler _scheduler = default!;
    private KsIntegrityReporter _reporter = default!;

    private bool _enabled;
    private bool _captureWanted;
    private bool _signaturesCollected;

    private sealed class PendingChallenge
    {
        public readonly byte[] Nonce;
        public readonly TimeSpan Deadline;

        public PendingChallenge(byte[] nonce, TimeSpan deadline)
        {
            Nonce = nonce;
            Deadline = deadline;
        }
    }

    private PendingChallenge? _pendingChallenge;
    private TimeSpan _nextUnsolicitedReport;

    /// <summary>
    ///     Whether probes run and reports are sent: connected to a server that has the feature on. A replay, or a
    ///         client in the main menu, is neither.
    /// </summary>
    private bool Active => _enabled && _netManager.IsConnected;

    public void Initialize()
    {
        var surface = new KsIntegritySurface();
        _dependencyCollection.InjectDependencies(surface, oneOff: true);
        Initialize(surface);
    }

    /// <summary>
    ///     As <see cref="Initialize()"/>, reading the client through <paramref name="surface"/>.
    /// </summary>
    internal void Initialize(IKsIntegritySurface surface)
    {
        _reporter = new KsIntegrityReporter();
        _context = new KsIntegrityProbeContext(surface, new KsIntegrityTypeIndex(surface), _reporter, _canaries);
        _scheduler = new KsIntegrityScheduler(_context, CreateProbes());

        _netManager.RegisterNetMessage<KsIntegrityChallengeMessage>(OnChallenge);
        _netManager.RegisterNetMessage<KsIntegrityReportMessage>();
        _netManager.Connected += OnConnected;

        // The manager lives as long as the process, so nothing here is ever unsubscribed.
        _configurationManager.OnValueChanged(KsCCVars.IntegrityEnabled, value => _enabled = value, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.IntegrityLatencyRatio, value => _context.LatencyRatio = value, invokeImmediately: true);
        _configurationManager.OnValueChanged(KsCCVars.IntegrityLatencyFloorNs, value => _context.LatencyFloorNanoseconds = value, invokeImmediately: true);

        _reflectionManager.OnAssemblyAdded += OnAssemblyAdded;
    }

    /// <summary>
    ///     Every probe, in the order they are queued. F1, the command echo, has no class: see
    ///         <see cref="SendReport"/>.
    /// </summary>
    internal static List<KsIntegrityProbe> CreateProbes()
    {
        return new List<KsIntegrityProbe>
        {
            new KsIntegrityAssemblyListIdentityProbe(),
            new KsIntegrityAllTypesResultTypeProbe(),
            new KsIntegrityGetTypesArrayTypeProbe(),
            new KsIntegrityEnumeratorDisagreementProbe(),
            new KsIntegrityTypeMembershipProbe(),
            new KsIntegrityUnlistedModuleProbe(),
            new KsIntegrityDirectLookupProbe(),
            new KsIntegrityLatencyProbe(),
            new KsIntegrityBaitFrameProbe(),
            new KsIntegrityStackFrameAllowListProbe(),
            new KsIntegrityStackRootAnchorProbe(),
            new KsIntegritySelfCallCanaryProbe(),
            new KsIntegrityPersistenceTokenProbe(),
            new KsIntegrityUserDataExistsProbe(),
            new KsIntegrityUserDataOpenMissingProbe(),
            new KsIntegrityUserDataTruncateProbe(),
            new KsIntegrityUserDataNestedProbe(),
            new KsIntegrityUserDataStreamTypeProbe(),
        };
    }

    /// <summary>
    ///     Counts a call of a canary method. The method's first line calls this, so a patch that skips the method
    ///         skips the count.
    /// </summary>
    public void Touch(KsIntegrityCanary canary)
    {
        _canaries.Touch(canary);
    }

    private void OnConnected(object? sender, NetChannelArgs args)
    {
        // Sequence numbers and the schedule belong to one connection. Findings not yet sent are kept.
        _reporter.ResetConnection();
        _scheduler.Reset();
        _pendingChallenge = null;
        _nextUnsolicitedReport = TimeSpan.Zero;
        _signaturesCollected = false;
    }

    private void OnAssemblyAdded(object? sender, ReflectionUpdateEventArgs args)
    {
        // A late-loaded assembly is the event of interest: look again at everything that lists types.
        _context.TypeIndex.Invalidate();

        if (Active)
            _scheduler.EnqueueCadence(KsIntegrityCadence.AssemblyAdded);
    }

    private void OnChallenge(KsIntegrityChallengeMessage message)
    {
        // Off means off: no probe runs and nothing is sent, whatever arrives.
        if (!Active)
            return;

        if (message.ProtocolVersion != KsIntegrityProtocol.Version)
        {
            _netManager.ClientSendMessage(_reporter.BuildVersionMismatchReport(message.Nonce));
            return;
        }

        Capture(KsIntegrityCapturePoint.ChallengeHandler);

        _pendingChallenge = new PendingChallenge(message.Nonce, _gameTiming.RealTime + ChallengeDeadline);
        _context.ProbeMask = message.ProbeMask;
        _context.TokenToStore = message.Token;
        _context.PatcherTypeNames = CollectPatcherTypeNames();

        // The canaries run on every challenge, whatever the mask says.
        _scheduler.EnqueueMask(message.ProbeMask
                               | KsIntegrityProbes.MaskOf(KsIntegrityProbeId.SelfCallCanary)
                               | KsIntegrityProbes.MaskOf(KsIntegrityProbeId.PersistenceToken));
    }

    private List<string> CollectPatcherTypeNames()
    {
        var names = new List<string>(KsIntegrityBaseline.PatcherTypeNames);
        foreach (var signature in _prototypeManager.EnumeratePrototypes<KsIntegritySignaturePrototype>())
        {
            foreach (var typeName in signature.TypeNames)
            {
                if (!names.Contains(typeName))
                    names.Add(typeName);
            }
        }

        return names;
    }

    /// <summary>
    ///     Runs what is due, within the frame's budget. Called from the entry point's frame update.
    /// </summary>
    public void FrameUpdate()
    {
        if (!Active)
            return;

        if (_captureWanted)
        {
            _captureWanted = false;
            Capture(KsIntegrityCapturePoint.FrameUpdate);
        }

        if (!_signaturesCollected)
        {
            // Prototypes have loaded by the time a connected client draws a frame.
            _signaturesCollected = true;
            _context.PatcherTypeNames = CollectPatcherTypeNames();
        }

        var now = _gameTiming.RealTime;

        // No unasked run starts while a challenge is being answered: the report should carry what was asked for.
        if (_pendingChallenge == null && _scheduler.QueueDue(now, _random.NextFloat))
            _captureWanted = true;

        _scheduler.RunFrame();

        if (_pendingChallenge is { } challenge)
        {
            if (!_scheduler.Idle && now < challenge.Deadline)
                return;

            _pendingChallenge = null;
            _context.ProbeMask = KsIntegrityProbes.AllMask;
            SendReport(challenge.Nonce);
            return;
        }

        if (_reporter.HasUnsentDefinitive && now >= _nextUnsolicitedReport)
        {
            _nextUnsolicitedReport = now + UnsolicitedReportInterval;
            SendReport(nonce: null);
        }
    }

    private void Capture(KsIntegrityCapturePoint point)
    {
        try
        {
            _context.CapturedStacks[(int)point] = _context.Surface.GetStackTrace();
        }
        catch (Exception exception)
        {
            _context.CheckException(exception);
        }
    }

    /// <summary>
    ///     Sends the report, and for a challenge the echo command beside it.
    /// </summary>
    private void SendReport(byte[]? nonce)
    {
        if (nonce != null)
        {
            // F1, the command echo. The reference launcher drops outgoing console commands it does not know. The
            // server gets the report and no command, and that comparison is the server's.
            var startTimestamp = _context.Surface.GetTimestamp();
            try
            {
                _context.Surface.SendServerCommand($"{KsIntegrityProtocol.EchoCommand} {Convert.ToHexString(nonce)}");
            }
            catch (Exception exception)
            {
                _context.CheckException(exception);
            }

            _reporter.RecordRun(KsIntegrityProbeId.CommandEcho, _context.ElapsedMicroseconds(startTimestamp));
        }

        _netManager.ClientSendMessage(_reporter.BuildReport(nonce, _context.StoredToken));
    }

    /// <summary>
    ///     Runs every probe <paramref name="mask"/> selects to the end, at once, and returns what they found
    ///         without sending or forgetting it. For tests.
    /// </summary>
    internal List<KsIntegrityFinding> RunNow(uint mask)
    {
        Capture(KsIntegrityCapturePoint.FrameUpdate);
        _context.PatcherTypeNames = CollectPatcherTypeNames();
        _scheduler.EnqueueMask(mask);
        _scheduler.RunToCompletion();
        return _reporter.PendingFindings();
    }
}
