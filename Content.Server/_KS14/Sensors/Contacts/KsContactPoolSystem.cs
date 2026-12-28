using System.Numerics;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     What each grid knows (<see cref="KsSensorContactPoolComponent"/>): files what its own sensors detected and what its
///         datalinks relayed, names emitters and keeps the emission log. <see cref="KsContactExpirySystem"/> ages it.
/// </summary>
public sealed partial class KsContactPoolSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;

    /// <inheritdoc cref="KsCCVars.SensorsUpdateInterval"/>
    private TimeSpan _updateInterval;

    /// <summary>
    ///     Sources older than this are pruned from a contact (the freshest one is always
    ///         kept for attribution). Backed by <see cref="KsCCVars.SensorsSourceRetention"/>.
    /// </summary>
    public TimeSpan SourceRetention { get; private set; }

    /// <summary>
    ///     Base number of ticks a contact stays a live track after its last sighting.
    ///         Backed by <see cref="KsCCVars.SensorsLiveWindowTicks"/>.
    /// </summary>
    private int _liveWindowTicks;

    /// <summary>
    ///     Emission-log ring size. Backed by <see cref="KsCCVars.SensorsEmissionLogEntries"/>.
    /// </summary>
    private int _emissionLogEntries;

    /// <summary>
    ///     The next emitter designation number ("E-004"). One counter for every pool, so two grids that each
    ///         heard a different emitter never give both the same label, which a datalink would then put side by
    ///         side on one console. It only goes up: a number a dead emitter had would relabel history.
    /// </summary>
    private int _nextDesignation = 1;

    /// <summary>Scratch: the sources of the relayed record being ingested that are within the hop limit.</summary>
    private readonly List<KsSourceRecord> _ingestedSources = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.SensorsUpdateInterval, value => _updateInterval = TimeSpan.FromSeconds(value), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.SensorsSourceRetention, value => SourceRetention = TimeSpan.FromSeconds(value), invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.SensorsLiveWindowTicks, value => _liveWindowTicks = value, invokeImmediately: true);
        Subs.CVar(_configurationManager, KsCCVars.SensorsEmissionLogEntries, value => _emissionLogEntries = Math.Max(1, value), invokeImmediately: true);
    }

    [SubscribeLocalEvent]
    private void OnRoundRestartCleanup(RoundRestartCleanupEvent args)
    {
        _nextDesignation = 1;
    }

    public KsLiveWindow GetLiveWindow(TimeSpan curTime)
    {
        return new KsLiveWindow(curTime, _updateInterval, _liveWindowTicks);
    }

    public void MarkChanged(EntityUid gridUid)
    {
        if (TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
            pool.Changed = true;
    }

    /// <summary>
    ///     Adds the grids whose pool changed since this was last asked.
    /// </summary>
    public void TakeChanged(HashSet<EntityUid> gridUids)
    {
        var query = EntityQueryEnumerator<KsSensorContactPoolComponent>();
        while (query.MoveNext(out var gridUid, out var pool))
        {
            if (!pool.Changed)
                continue;

            pool.Changed = false;
            gridUids.Add(gridUid);
        }
    }

    /// <summary>
    ///     Appends one entry to a grid pool's emission log, dropping the oldest past the
    ///         ring cap, and marks the pool changed so the push fires.
    /// </summary>
    public void AppendEmissionLog(KsSensorContactPoolComponent pool, KsEmissionLogKind kind, string? designation, string? name)
    {
        pool.EmissionLog.Add(new KsEmissionLogEntry(_timing.CurTime, kind, designation, name));

        var excess = pool.EmissionLog.Count - _emissionLogEntries;
        if (excess > 0)
            pool.EmissionLog.RemoveRange(0, excess);

        pool.Changed = true;
    }

    /// <summary>
    ///     Ties the contact's bearing strobe to the grid it has just been shown from.
    /// </summary>
    /// <seealso cref="KsContactRecord.StrobeGrid"/>
    public void PinStrobe(KsContactRecord record, NetEntity measuringGrid)
    {
        record.StrobeGrid = measuringGrid;
    }

    /// <inheritdoc cref="PinStrobe"/>
    public void ReleaseStrobe(KsContactRecord record)
    {
        record.StrobeGrid = null;
    }

    #region Own sensors

    /// <summary>
    ///     Life signs are sweep-fresh: wiped before each one, so a sweep that resolves nothing
    ///         reads back as nothing, marking Changed so an emptied picture pushes once.
    /// </summary>
    public void ClearLifeSigns()
    {
        var query = EntityQueryEnumerator<KsSensorContactPoolComponent>();
        while (query.MoveNext(out _, out var pool))
        {
            if (pool.LifeSigns.Count == 0 && pool.LifeSignFloaters.Count == 0)
                continue;

            pool.LifeSigns.Clear();
            pool.LifeSignFloaters.Clear();
            pool.Changed = true;
        }
    }

    /// <summary>Co-tracking IRSTs report the same everyone-aboard list, so the first writer wins; floaters union by creature since lines of sight differ.</summary>
    public void MergeLifeSigns(KsSensorContactPoolComponent pool, Dictionary<EntityUid, List<Vector2>>? aboard, Dictionary<EntityUid, Vector2>? floaters, MapId mapId)
    {
        if (aboard != null)
        {
            foreach (var (grid, offsets) in aboard)
                pool.LifeSigns.TryAdd(grid, offsets);
        }

        if (floaters != null)
        {
            foreach (var (creature, pos) in floaters)
                pool.LifeSignFloaters.TryAdd(creature, pos);
        }

        pool.LifeSignsMapId = mapId;
        pool.Changed = true;
    }

    /// <summary>
    ///     What a sensor is filed under: its prototype, for each client to translate, unless somebody renamed it.
    /// </summary>
    public KsSensorName GetSensorName(EntityUid sensorUid)
    {
        var metadataComponent = MetaData(sensorUid);
        return metadataComponent.EntityPrototype is { } prototype && metadataComponent.EntityName == prototype.Name
            ? new KsSensorName(prototype.ID, null)
            : new KsSensorName(null, metadataComponent.EntityName);
    }

    public void MergeDetection(KsSensorContactPoolComponent pool, KsSensorDetection detection, KsSourceRecord source, MapId mapId)
    {
        var record = GetOrNewRecord(pool, detection.TargetGrid);

        if (source.LastSeen >= record.LastSeen)
        {
            record.MapId = mapId;
            record.WorldPosition = detection.WorldPosition;
            record.Rotation = detection.Rotation;
            record.LinearVelocity = detection.LinearVelocity;
            record.Static = detection.Static;
            record.LocalBounds = detection.LocalBounds;
            record.LocalCenter = detection.LocalCenter;
            record.LastSeen = source.LastSeen;
            pool.Changed = true;
        }

        if (UpsertSource(record, source))
            pool.Changed = true;

        if (LearnIntel(record, source.Intel, source.LastSeen, source.Name))
            pool.Changed = true;

        // First filing from an emitter-class source names the emitter ("E-004").
        // Own sweeps only reach here (relays go through Ingest, which carries the
        // designation with the record), so the assigning grid is this pool's own:
        // for a zero-hop source, SourceGridNet IS the pool grid.
        if (record.Designation == null && KsContactRules.IsEmitterClass(source.Type))
        {
            record.Designation = $"E-{_nextDesignation:000}";
            _nextDesignation++;
            record.FirstSeen = source.LastSeen;
            record.DesignatedBy = source.SourceGridNet;
            pool.Changed = true;
            // The emission-log entry comes from the expiry pass's emitter-live edge
            // detector, which also covers re-acquisitions and relayed tracks.
        }
    }

    /// <summary>
    ///     Folds a source's freshly detected intel and name into a record's sticky
    ///         last-known store: for every readout whose prototype is
    ///         <see cref="KsSensorIntelPrototype.Sticky"/>, and for the name, keeps the
    ///         newest value so it survives after the detecting sensor loses track (a
    ///         mass/size read by a visual pass stays under IRST-only tracking).
    ///         Non-sticky readouts are skipped: they come straight from the live sources
    ///         in the picture. Returns whether anything changed.
    /// </summary>
    public bool LearnIntel(KsContactRecord record, Dictionary<ProtoId<KsSensorIntelPrototype>, KsIntelReadout>? intel, TimeSpan seen, string? name)
    {
        var changed = false;

        if (intel != null)
        {
            foreach (var (field, value) in intel)
            {
                if (!ProtoMan.TryIndex(field, out var proto) || !proto.Sticky)
                    continue;

                if (record.KnownIntel.TryGetValue(field, out var existing) && seen <= existing.Seen)
                    continue;

                record.KnownIntel[field] = new KsKnownIntel(value, seen);
                changed = true;
            }
        }

        if (name != null && seen > record.KnownNameSeen)
        {
            record.KnownName = name;
            record.KnownNameSeen = seen;
            changed = true;
        }

        return changed;
    }

    private KsContactRecord GetOrNewRecord(KsSensorContactPoolComponent pool, EntityUid target)
    {
        if (pool.Contacts.TryGetValue(target, out var record))
            return record;

        record = new KsContactRecord
        {
            TargetGrid = target,
            TargetNet = GetNetEntity(target),
        };
        pool.Contacts[target] = record;
        return record;
    }

    /// <summary>
    ///     Inserts or updates the per-origin-sensor source record for a contact, keeping
    ///         the freshest (lowest-hop) report when the same origin sensor reports
    ///         again. Returns true only when the stored record actually changed, so
    ///         callers know whether to re-send.
    /// </summary>
    private static bool UpsertSource(KsContactRecord record, KsSourceRecord source)
    {
        if (record.Sources.TryGetValue(source.Sensor, out var existing)
            && (existing.LastSeen > source.LastSeen
                || existing.LastSeen == source.LastSeen && existing.Hops <= source.Hops))
        {
            return false;
        }

        record.Sources[source.Sensor] = source;
        return true;
    }

    #endregion

    #region Datalink

    /// <summary>
    ///     Files what one transmitter sent, one hop further on.
    /// </summary>
    public void Ingest(KsSensorContactPoolComponent pool, EntityUid poolGrid, List<KsContactRecord> snapshot, int hopLimit, TimeSpan curTime)
    {
        foreach (var incoming in snapshot)
        {
            if (incoming.TargetGrid == poolGrid)
                continue;

            // If every incoming source is already at the hop limit, relaying this contact
            // would mint a sourceless record: it never prunes (source pruning keeps the
            // freshest, expiry only tombstones via own sensors), renders as a phantom
            // default-tier blip and rebroadcasts onward, cascading the target's position
            // past the hop cap HopLimit exists to enforce. Drop it before the record is
            // ever created.
            var freshestSeen = CollectSourcesWithinHopLimit(incoming, hopLimit);
            if (_ingestedSources.Count == 0)
                continue;

            // The sighting the rest of the record comes from may be one that travelled too far. Its position must
            // not arrive with an older source that didn't, and without a position there's no track to start.
            var sightingSurvives = freshestSeen >= incoming.LastSeen;
            if (!sightingSurvives && !pool.Contacts.ContainsKey(incoming.TargetGrid))
                continue;

            var record = GetOrNewRecord(pool, incoming.TargetGrid);

            if (sightingSurvives)
            {
                IngestSighting(pool, record, incoming);
                IngestKnownIntel(pool, record, incoming);
            }

            // Judged over both sides together: taking in a source that expiry then prunes again would mark the
            //      pool changed, and rebuild every console, each tick for as long as the ally sends it.
            var kept = new KsKeptSources(curTime - SourceRetention);
            foreach (var source in record.Sources.Values)
                kept.Consider(source);
            foreach (var source in _ingestedSources)
                kept.Consider(source);

            foreach (var source in _ingestedSources)
            {
                if (kept.Keeps(source) && UpsertSource(record, source))
                    pool.Changed = true;
            }

            IngestDesignation(pool, record, incoming);
        }
    }

    /// <summary>
    ///     Fills <see cref="_ingestedSources"/> with the sources of a relayed record that are still within
    ///         <paramref name="hopLimit"/> one hop on. Returns when the freshest of them saw the target.
    /// </summary>
    private TimeSpan CollectSourcesWithinHopLimit(KsContactRecord incoming, int hopLimit)
    {
        _ingestedSources.Clear();
        var freshestSeen = TimeSpan.MinValue;

        foreach (var source in incoming.Sources.Values)
        {
            if (source.Hops + 1 > hopLimit)
                continue;

            _ingestedSources.Add(source with { Hops = source.Hops + 1 });

            if (source.LastSeen > freshestSeen)
                freshestSeen = source.LastSeen;
        }

        return freshestSeen;
    }

    private static void IngestSighting(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        if (incoming.LastSeen <= record.LastSeen)
            return;

        record.MapId = incoming.MapId;
        record.WorldPosition = incoming.WorldPosition;
        record.Rotation = incoming.Rotation;
        record.LinearVelocity = incoming.LinearVelocity;
        record.Static = incoming.Static;
        record.LocalBounds = incoming.LocalBounds;
        record.LocalCenter = incoming.LocalCenter;
        record.LastSeen = incoming.LastSeen;
        pool.Changed = true;
    }

    /// <summary>
    ///     Sticky intel and name ride the relay so a receiver that later loses the
    ///         source keeps the last-known readout, exactly as an own-sensor track does.
    /// </summary>
    private static void IngestKnownIntel(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        foreach (var (field, known) in incoming.KnownIntel)
        {
            if (record.KnownIntel.TryGetValue(field, out var existing) && known.Seen <= existing.Seen)
                continue;

            record.KnownIntel[field] = known;
            pool.Changed = true;
        }

        if (incoming.KnownName != null && incoming.KnownNameSeen > record.KnownNameSeen)
        {
            record.KnownName = incoming.KnownName;
            record.KnownNameSeen = incoming.KnownNameSeen;
            pool.Changed = true;
        }
    }

    private static void IngestDesignation(KsSensorContactPoolComponent pool, KsContactRecord record, KsContactRecord incoming)
    {
        // Designations converge fleet-wide on the earliest assignment: two grids that
        // independently designated the same emitter settle on whoever filed it first,
        // tie broken by the lower assigning grid so both sides pick the same winner
        // (the TARGET entity is identical on both sides and cannot break the tie).
        // The metadata is adopted even when the visible string happens to match (both
        // pools independently picked "E-001"): otherwise the two sides keep different
        // FirstSeen keys for one label and a later three-way conflict resolves
        // differently on each.
        if (incoming.Designation == null)
            return;

        var adopt = record.Designation == null
            || incoming.FirstSeen < record.FirstSeen
            || incoming.FirstSeen == record.FirstSeen && incoming.DesignatedBy.CompareTo(record.DesignatedBy) < 0;

        if (adopt
            && (record.Designation != incoming.Designation
                || record.FirstSeen != incoming.FirstSeen
                || record.DesignatedBy != incoming.DesignatedBy))
        {
            // Only a visible label change re-pushes consoles; the metadata
            // alone renders nothing.
            if (record.Designation != incoming.Designation)
                pool.Changed = true;

            record.Designation = incoming.Designation;
            record.FirstSeen = incoming.FirstSeen;
            record.DesignatedBy = incoming.DesignatedBy;
        }
    }

    #endregion
}
