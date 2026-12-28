using System.Numerics;
using Content.Server._KS14.Sensors.Consoles;
using Content.Server._KS14.Sensors.Emissions;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     Turns what a grid knows into what its consoles may show. The pool holds the truth, so this is where whatever the
///         grid's sensors have not earned is left out.
/// </summary>
public sealed partial class KsContactPictureSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsEmissionSystem _emissions = default!;
    [Dependency] private KsSensorCoverageSystem _coverage = default!;

    /// <summary>
    ///     Bearing drift rate (deg/s) above which a track reads DRIFTING.
    ///         Backed by <see cref="KsCCVars.SensorsDriftThreshold"/>.
    /// </summary>
    private float _driftThreshold;

    private bool _sharing;
    private readonly Dictionary<EntityUid, List<KsSensorContactState>> _sharedContacts = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.SensorsDriftThreshold, value => _driftThreshold = value, invokeImmediately: true);
    }

    /// <summary>
    ///     Until <see cref="EndShare"/>, builds the contacts once for all the consoles of a grid, which show the same ones.
    ///         Only for the length of one push: anything between pushes may have changed them.
    /// </summary>
    public void BeginShare()
    {
        _sharing = true;
    }

    /// <inheritdoc cref="BeginShare"/>
    public void EndShare()
    {
        _sharing = false;
        _sharedContacts.Clear();
    }

    [SubscribeLocalEvent]
    private void OnCollectNavContacts(ref KsCollectNavContactsEvent ev)
    {
        if (ev.Grid is not { } gridUid)
            return;

        // Contacts need a pool; coverage does not (a sensor with nothing in sight still
        // draws its empty field of view).
        if (TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
        {
            ev.Contacts = GetContactStates(gridUid, pool);

            // Copied, not shared: BUI state serialization is deferred, and the pool's
            // ring mutates every tick.
            if (pool.EmissionLog.Count > 0)
                ev.EmissionLog = new List<KsEmissionLogEntry>(pool.EmissionLog);

            if ((pool.LifeSigns.Count > 0 || pool.LifeSignFloaters.Count > 0)
                && pool.LifeSignsMapId == Transform(gridUid).MapID)
            {
                ev.LifeSigns = BuildLifeSignStates(pool, ev.Contacts);
            }
        }

        ev.Regions = _coverage.GetRegions(gridUid);

        ev.Jammed = _emissions.IsGridJammed(gridUid);
        (ev.HasRadar, ev.RadarActive) = _emissions.GridRadarState(gridUid);
        (ev.HasJammer, ev.JammerActive) = _emissions.GridJammerState(gridUid);
        ev.HasElint = _emissions.GridHasElint(gridUid);
        ev.HasRwr = _emissions.GridHasRwr(gridUid);

        // Emission truth, not the toggles: an unpowered radar left switched on
        // reports RadarActive without actually deafening the ELINT.
        ev.ElintDeaf = ev.HasElint && _emissions.IsGridEmitting(gridUid);
    }

    /// <summary>
    ///     Whether a console on <paramref name="gridUid"/> may order focus analysis on
    ///         <paramref name="target"/>: the pool must currently ROSTER it as a
    ///         designated emitter (designated AND not tombstoned AND on the console's
    ///         map), the exact visibility test the roster applies.
    ///         Anything less is an oracle: a designated-but-hidden record (confirmed
    ///         gone, or charted on another map) survives in the pool exactly as long as
    ///         its grid is alive, so accepting it would let a modified client probe
    ///         hidden records and read "escaped vs destroyed" off the observable focus
    ///         state.
    /// </summary>
    public bool CanFocusContact(EntityUid gridUid, EntityUid target)
    {
        if (!TryComp<KsSensorContactPoolComponent>(gridUid, out var pool)
            || !pool.Contacts.TryGetValue(target, out var record))
            return false;

        return record.Designation != null
            && IsCharted(record, Transform(gridUid).MapID);
    }

    /// <summary>
    ///     The wire carries bare positions, never identity. Aboard dots ship only for
    ///         Exact-quality contacts the snapshot carries: gating client-side would
    ///         let a modified client read the crew layout of a withheld hull.
    /// </summary>
    private List<KsLifeSignState>? BuildLifeSignStates(KsSensorContactPoolComponent pool, List<KsSensorContactState>? contacts)
    {
        var states = new List<KsLifeSignState>();

        if (pool.LifeSigns.Count > 0 && contacts != null)
        {
            var shown = new HashSet<NetEntity>(contacts.Count);
            foreach (var contact in contacts)
            {
                if (contact.Quality == KsPositionQuality.Exact)
                    shown.Add(contact.Grid);
            }

            foreach (var (grid, offsets) in pool.LifeSigns)
            {
                // TargetNet, not GetNetEntity: the grid may have died since the sweep.
                if (!pool.Contacts.TryGetValue(grid, out var record) || !shown.Contains(record.TargetNet))
                    continue;

                foreach (var offset in offsets)
                    states.Add(new KsLifeSignState(record.TargetNet, offset));
            }
        }

        foreach (var pos in pool.LifeSignFloaters.Values)
            states.Add(new KsLifeSignState(null, pos));

        return states.Count > 0 ? states : null;
    }

    private List<KsSensorContactState> GetContactStates(EntityUid gridUid, KsSensorContactPoolComponent pool)
    {
        if (!_sharing)
            return BuildContactStates(gridUid, pool);

        if (!_sharedContacts.TryGetValue(gridUid, out var states))
            _sharedContacts[gridUid] = states = BuildContactStates(gridUid, pool);

        return states;
    }

    private List<KsSensorContactState> BuildContactStates(EntityUid gridUid, KsSensorContactPoolComponent pool)
    {
        var states = new List<KsSensorContactState>(pool.Contacts.Count);
        var viewer = new Viewer(gridUid, pool, Transform(gridUid).MapID, _contactPools.GetLiveWindow(_timing.CurTime));
        var focusProgress = CollectFocusProgress(gridUid);

        foreach (var record in pool.Contacts.Values)
        {
            if (record.TargetGrid == gridUid || !IsCharted(record, viewer.MapId))
                continue;

            // Defensive: a sourceless record has no provenance and no real tier, so
            // it must never surface (the ingest hop-limit guard prevents minting one;
            // this stops any future path from drawing a phantom default-tier blip).
            if (KsContactRules.PickWinningSource(record, viewer.Window) is not { } winner)
                continue;

            var state = BuildContactState(viewer, record, winner);
            if (focusProgress != null && focusProgress.TryGetValue(record.TargetGrid, out var progress))
            {
                state.Focused = true;
                state.AnalysisProgress = progress;
            }

            states.Add(state);
        }

        return states;
    }

    /// <summary>
    ///     Whether a console on that map lists the contact. One our own sensors confirmed gone stays in the
    ///         pool only to fend off stale relays. One charted on another map stays in memory, but its
    ///         coordinates mean nothing here.
    /// </summary>
    private static bool IsCharted(KsContactRecord record, MapId mapId)
    {
        return !record.IsTombstoned && record.MapId == mapId;
    }

    /// <summary>
    ///     The winning source dictates the contact's tier (colour), render shape and velocity, so a
    ///         heading-hiding source never erases motion a revealing one reported. The name is sticky,
    ///         so a nameless IRST track still shows one an earlier visual pass learned.
    /// </summary>
    private KsSensorContactState BuildContactState(Viewer viewer, KsContactRecord record, KsSourceRecord winner)
    {
        var (band, pattern) = KsContactRules.PickEmissionIdentity(record);

        // Security invariant: a Bearing-quality state carries NO position block. It's left empty
        // here, not hidden client-side, because the client cannot render what it never receives.
        var state = new KsSensorContactState
        {
            Grid = record.TargetNet,
            Name = record.KnownName,
            Live = viewer.Window.IsLive(record),
            LastSeen = record.LastSeen,
            RenderMode = KsContactRenderMode.Blip,
            Type = winner.Type,
            Quality = KsContactRules.GetShownQuality(record, viewer.Window),
            Intel = BuildIntel(record),
            Sources = BuildSources(record),
            Designation = record.Designation,
            Band = band,
            Pattern = pattern,
            // The emission-log edge detector's current state, not a re-derivation: the
            // wire flag and the log lines must never disagree about whether an emitter is
            // being heard right now.
            EmitterLive = record.WasEmitterLive,
        };

        if (state.Quality == KsPositionQuality.Bearing)
            AddStrobe(state, viewer, record);
        else
            AddPosition(state, record, winner);

        return state;
    }

    private void AddPosition(KsSensorContactState state, KsContactRecord record, KsSourceRecord winner)
    {
        // A revealed position releases the strobe-anchor pin: after the client has
        // legitimately seen the fix, a later re-bearing from a new anchor teaches
        // it nothing it was not shown.
        _contactPools.ReleaseStrobe(record);

        state.WorldPosition = record.WorldPosition;
        state.Rotation = record.Rotation;
        // From the winning source, not the record: only that source's own
        // reveal-velocity gating decides what heading the console draws.
        state.LinearVelocity = winner.LinearVelocity;
        state.Static = record.Static;
        state.RenderMode = winner.RenderMode;
        state.LocalBounds = record.LocalBounds;
        state.LocalCenter = record.LocalCenter;
        // The heard-emission product survives the fix: closing in and
        // earning a position must not read back as SIGNAL loss.
        state.SignalStrength = KsContactRules.PickHeardSignal(record);
    }

    /// <summary>
    ///     Adds the ONE bearing strobe a Bearing-quality contact may show, or none: then the contact is roster-only.
    ///         Security invariant: two true centrelines from distinct origins intersect at the
    ///         withheld position, so multi-source bearings live server-side only; the
    ///         moment two of them pass the baseline test the contact IS Exact and the
    ///         plot may show the fix instead.
    ///     The anchor is PINNED per contact (<see cref="KsContactRecord.StrobeGrid"/>):
    ///         once a strobe has been shown from one measuring grid, no other grid's
    ///         centreline is ever shown for the same still-Bearing contact, or the two
    ///         rays observed over time would intersect at a static target's withheld
    ///         position, sidestepping the triangulation baseline gate. The pin is
    ///         released when the contact goes Exact: the fix was legitimately shown, so
    ///         a fresh anchor afterwards adds nothing. With nothing to show it stays, or the
    ///         next snapshot could re-anchor at a different grid.
    /// </summary>
    private void AddStrobe(KsSensorContactState state, Viewer viewer, KsContactRecord record)
    {
        if (PickStrobeSource(viewer, record, out var origin) is not { } source)
            return;

        _contactPools.PinStrobe(record, source.SourceGridNet);

        // The strobe's own strength, so the panel and the drawn wedge agree.
        var strength = KsContactRules.QuantizeSignal(source.SignalStrength);
        state.SignalStrength = strength;
        state.Stability = ClassifyStability(source);
        state.Bearing = new KsBearingLine(source.SourceGridNet, origin, source.Bearing, source.BearingAccuracy, strength, source.LastSeen);
    }

    /// <summary>
    ///     The viewing grid's own freshest bearing wins; otherwise the lowest-hop
    ///         freshest relay whose measuring ally may be shown.
    /// </summary>
    private KsSourceRecord? PickStrobeSource(Viewer viewer, KsContactRecord record, out Vector2 origin)
    {
        var gridNet = GetNetEntity(viewer.Grid);
        KsSourceRecord? best = null;
        origin = default;

        foreach (var source in record.Sources.Values)
        {
            if (source.Quality != KsPositionQuality.Bearing
                || record.StrobeGrid != null && source.SourceGridNet != record.StrobeGrid
                || best != null && !IsBetterStrobe(source, best, gridNet))
                continue;

            var sourceOrigin = source.BearingOrigin;
            if (source.SourceGridNet != gridNet && !TryGetShownAllyPosition(viewer, source.SourceGridNet, out sourceOrigin))
                continue;

            best = source;
            origin = sourceOrigin;
        }

        return best;
    }

    private static bool IsBetterStrobe(KsSourceRecord source, KsSourceRecord best, NetEntity gridNet)
    {
        var own = source.SourceGridNet == gridNet;
        if (own != (best.SourceGridNet == gridNet))
            return own;

        if (!own && source.Hops != best.Hops)
            return source.Hops < best.Hops;

        return source.LastSeen > best.LastSeen;
    }

    /// <summary>
    ///     The apex of a relayed strobe is the position WE know for the measuring
    ///         ally (its datalink self-report), never the ally's true measured origin:
    ///         our record of the ally may be staler than its relayed bearing, and
    ///         anchoring the wedge at the fresher truth would hand the viewer the ally's
    ///         real position. The same rule demands the ally's own shown quality be
    ///         Exact: every pool record holds the truth, so an ally we merely bearing-know
    ///         (say, our ELINT hearing an announce-nothing relay ship's radar) has an
    ///         accurate WorldPosition its own contact state deliberately withholds, and
    ///         anchoring there would leak it. No revealable ally position, no strobe.
    /// </summary>
    private bool TryGetShownAllyPosition(Viewer viewer, NetEntity allyNet, out Vector2 position)
    {
        position = default;

        if (!TryGetEntity(allyNet, out var ally)
            || !viewer.Pool.Contacts.TryGetValue(ally.Value, out var record)
            || !IsCharted(record, viewer.MapId)
            || KsContactRules.GetShownQuality(record, viewer.Window) != KsPositionQuality.Exact)
            return false;

        position = record.WorldPosition;
        return true;
    }

    /// <summary>
    ///     The viewing grid's ELINT focus state, keyed by focused target grid: the best
    ///         analysis progress across the grid's arrays. Null when nothing on the grid
    ///         is focusing (the common case, so no allocation).
    /// </summary>
    private Dictionary<EntityUid, float>? CollectFocusProgress(EntityUid gridUid)
    {
        Dictionary<EntityUid, float>? result = null;

        var query = EntityQueryEnumerator<KsElintComponent, TransformComponent>();
        while (query.MoveNext(out _, out var elint, out var xform))
        {
            if (xform.GridUid != gridUid || elint.FocusTarget is not { } target || Deleted(target))
                continue;

            result ??= new Dictionary<EntityUid, float>();
            if (!result.TryGetValue(target, out var best) || elint.FocusProgress > best)
                result[target] = elint.FocusProgress;
        }

        return result;
    }

    /// <summary>
    ///     Classifies the strobe source's bearing drift from its last two measurements:
    ///         at or under the drift-threshold CVar reads STABLE, above it DRIFTING, no
    ///         history UNKNOWN.
    /// </summary>
    private KsBearingStability ClassifyStability(KsSourceRecord source)
    {
        if (source.PrevBearingAt == TimeSpan.MinValue || source.LastSeen <= source.PrevBearingAt)
            return KsBearingStability.Unknown;

        var dt = (source.LastSeen - source.PrevBearingAt).TotalSeconds;
        var rate = Math.Abs(Angle.ShortestDistance(source.PrevBearing, source.Bearing).Degrees) / dt;
        return rate <= _driftThreshold ? KsBearingStability.Stable : KsBearingStability.Drifting;
    }

    private List<(ProtoId<KsSensorIntelPrototype>, KsIntelReadout)> BuildIntel(KsContactRecord record)
    {
        var result = new List<(ProtoId<KsSensorIntelPrototype>, KsIntelReadout)>();

        // Sticky readouts persist as last-known values, so a field a visual pass resolved
        // stays visible under IRST-only tracking. Non-sticky readouts come from the
        // current sources (freshest wins) and clear once none reports them.
        foreach (var (intel, known) in record.KnownIntel)
            result.Add((intel, known.Value));

        var merged = new Dictionary<ProtoId<KsSensorIntelPrototype>, (TimeSpan Seen, KsIntelReadout Value)>();
        foreach (var source in record.Sources.Values)
        {
            if (source.Intel == null)
                continue;

            foreach (var (intel, value) in source.Intel)
            {
                // Sticky keys are served from KnownIntel above; never from a source.
                if (record.KnownIntel.ContainsKey(intel)
                    || ProtoMan.TryIndex(intel, out var proto) && proto.Sticky)
                    continue;

                if (!merged.TryGetValue(intel, out var existing) || source.LastSeen > existing.Seen)
                    merged[intel] = (source.LastSeen, value);
            }
        }

        foreach (var (intel, entry) in merged)
        {
            result.Add((intel, entry.Value));
        }

        result.Sort((a, b) =>
        {
            var orderA = ProtoMan.TryIndex(a.Item1, out var protoA) ? protoA.Order : 0;
            var orderB = ProtoMan.TryIndex(b.Item1, out var protoB) ? protoB.Order : 0;
            return orderA != orderB ? orderA.CompareTo(orderB) : string.Compare(a.Item1.Id, b.Item1.Id, StringComparison.Ordinal);
        });

        return result;
    }

    private static List<KsContactSource> BuildSources(KsContactRecord record)
    {
        var result = new List<KsContactSource>(record.Sources.Count);

        foreach (var source in record.Sources.Values)
        {
            result.Add(new KsContactSource(source.SensorNet, source.SensorName, source.SourceGridNet, source.SourceGridName, source.Hops, source.LastSeen, source.Type, source.Quality));
        }

        // Own sensors first, then freshest.
        result.Sort((a, b) => a.Hops != b.Hops ? a.Hops.CompareTo(b.Hops) : b.LastSeen.CompareTo(a.LastSeen));
        return result;
    }

    /// <summary>
    ///     Whose consoles a picture is for, and what decides what they may show.
    /// </summary>
    private readonly record struct Viewer(EntityUid Grid, KsSensorContactPoolComponent Pool, MapId MapId, KsLiveWindow Window);
}
