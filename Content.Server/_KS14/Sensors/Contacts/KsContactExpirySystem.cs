using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Sensors;
using Robust.Shared.Map;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     Ages what each grid knows: lets live tracks decay to memories, forgets sources too old to matter, and hides
///         a memory once one of the grid's own sensors sees that nothing is there.
/// </summary>
public sealed partial class KsContactExpirySystem : EntitySystem
{
    [Dependency] private KsContactPoolSystem _contactPools = default!;
    [Dependency] private KsSensorSystem _sensors = default!;

    /// <summary>
    ///     Scratch, rebuilt each expiry pass: every operational sensor grouped by
    ///         the grid it rides, so a grid's memory ghosts can be tested against
    ///         its own sensors' current view (the "look and it's gone" prune).
    /// </summary>
    private readonly Dictionary<EntityUid, List<Entity<KsSensorComponent>>> _operationalSensorsByGrid = new();

    private readonly List<EntityUid> _deletedTargets = new();

    /// <summary>
    ///     Called on the sensor tick, once everything seen or relayed has been filed.
    /// </summary>
    public void Expire(TimeSpan curTime)
    {
        GatherOperationalSensors();

        var window = _contactPools.GetLiveWindow(curTime);

        var query = EntityQueryEnumerator<KsSensorContactPoolComponent, TransformComponent>();
        while (query.MoveNext(out var poolGrid, out var pool, out var poolXform))
        {
            // The pool rides a grid; its own sensors (if any) can vet its ghosts.
            var ownSensors = _operationalSensorsByGrid.GetValueOrDefault(poolGrid);

            _deletedTargets.Clear();
            foreach (var (target, record) in pool.Contacts)
            {
                // A deleted grid can never be re-detected; without this it would haunt
                // every linked pool forever.
                if (Deleted(record.TargetGrid))
                    _deletedTargets.Add(target);
                else
                    UpdateRecord(pool, record, poolXform.MapID, ownSensors, window);
            }

            foreach (var target in _deletedTargets)
                RemoveRecord(pool, target);
        }
    }

    private void UpdateRecord(KsSensorContactPoolComponent pool, KsContactRecord record, MapId poolMapId, List<Entity<KsSensorComponent>>? ownSensors, KsLiveWindow window)
    {
        var isLive = window.IsLive(record);

        // Look and it's gone: a memory ghost never times out on its own, it
        // persists until we can prove it wrong. If one of our own sensors now
        // plainly sees the spot the contact was last at (in range, clear line of
        // sight) and still detects nothing there, the target has moved or died. A
        // still-present target would have been re-seen by this same tick's sweep
        // and would read as live here, so only genuinely vacated spots get here.
        if (!isLive
            && ownSensors != null
            && record.MapId == poolMapId
            && IsSpotConfirmedEmpty(ownSensors, record.TargetGrid, poolMapId, record.WorldPosition))
        {
            Tombstone(pool, record, window.CurTime);
        }
        else
        {
            PruneSources(pool, record, window.CurTime);

            // Liveness is time-derived: a contact silently decays from a live track
            // to a memory ghost as its last sighting ages, mutating nothing else in
            // the pool. Without flagging the flip, the tick's change-gated push would
            // never fire and consoles would keep drawing a stale live track
            // indefinitely (a ghost only leaves on a confirmed-empty spot or a
            // deleted grid).
            var liveSources = window.CountLiveSources(record);
            if (isLive != record.WasLive || liveSources != record.LiveSources)
            {
                record.WasLive = isLive;
                record.LiveSources = liveSources;
                pool.Changed = true;
            }
        }

        // A tombstoned one too: confirming the spot empty on the very tick the emitter
        // track went stale must not swallow its "went silent" line.
        UpdateEmitterLive(pool, record, window);
    }

    /// <summary>
    ///     Hides the contact rather than deleting it: a linked ally may still be relaying
    ///         it, and deleting it outright would let the datalink re-ingest
    ///         re-create it every tick, thrash pool.Changed and re-push every console
    ///         forever. Keeping the record lets the ingest's freshness guards no-op it;
    ///         it stays hidden and unbroadcast until a newer sighting revives it.
    /// </summary>
    private static void Tombstone(KsSensorContactPoolComponent pool, KsContactRecord record, TimeSpan curTime)
    {
        if (!record.IsTombstoned)
        {
            record.WasLive = false;
            pool.Changed = true;
        }

        record.ConfirmedGoneAt = curTime;
    }

    private void RemoveRecord(KsSensorContactPoolComponent pool, EntityUid target)
    {
        // An emitter track whose grid died still deserves its log line;
        // the edge detector will never see this record again.
        if (pool.Contacts.TryGetValue(target, out var record) && record.WasEmitterLive)
            _contactPools.AppendEmissionLog(pool, KsEmissionLogKind.EmitterSilent, record.Designation, record.KnownName);

        pool.Contacts.Remove(target);
        pool.Changed = true;
    }

    private void PruneSources(KsSensorContactPoolComponent pool, KsContactRecord record, TimeSpan curTime)
    {
        if (record.Sources.Count <= 1)
            return;

        var kept = new KsKeptSources(curTime - _contactPools.SourceRetention);
        foreach (var source in record.Sources.Values)
            kept.Consider(source);

        foreach (var source in record.Sources.Values.ToArray())
        {
            if (kept.Keeps(source))
                continue;

            record.Sources.Remove(source.Sensor);
            pool.Changed = true;
        }
    }

    /// <summary>
    ///     Edge-detects whether a contact counts as a live emitter track (any live
    ///         emitter-class source) and logs the transitions on the pool's emission log.
    ///         Runs off the pool's own knowledge, so a relayed ELINT track logs exactly
    ///         like an own-sensor one and nothing unheard ever reaches the log.
    /// </summary>
    private void UpdateEmitterLive(KsSensorContactPoolComponent pool, KsContactRecord record, KsLiveWindow window)
    {
        var emitterLive = false;
        foreach (var source in record.Sources.Values)
        {
            if (KsContactRules.IsEmitterClass(source.Type) && window.IsLive(source))
            {
                emitterLive = true;
                break;
            }
        }

        if (emitterLive == record.WasEmitterLive)
            return;

        record.WasEmitterLive = emitterLive;
        _contactPools.AppendEmissionLog(pool,
            emitterLive ? KsEmissionLogKind.EmitterNew : KsEmissionLogKind.EmitterSilent,
            record.Designation,
            record.KnownName);
    }

    /// <summary>
    ///     Rebuilds <see cref="_operationalSensorsByGrid"/> for this expiry pass in one
    ///         pass over the sensors, sparing the ghost check from re-scanning every
    ///         sensor per pool.
    /// </summary>
    private void GatherOperationalSensors()
    {
        _operationalSensorsByGrid.Clear();

        var query = EntityQueryEnumerator<KsSensorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sensor, out var xform))
        {
            if (xform.GridUid is not { } gridUid)
                continue;

            if (!_sensors.IsSensorOperational((uid, sensor, xform)))
                continue;

            if (!_operationalSensorsByGrid.TryGetValue(gridUid, out var list))
            {
                list = new List<Entity<KsSensorComponent>>();
                _operationalSensorsByGrid[gridUid] = list;
            }

            list.Add((uid, sensor));
        }
    }

    /// <summary>
    ///     Whether any of the grid's own sensors currently has a clear, in-range view of
    ///         <paramref name="worldPos"/>, i.e. it would have detected a target sitting
    ///         there. Asks each sensor's behavior system with
    ///         <see cref="KsSensorPointVisibleEvent"/> so the answer uses the exact
    ///         line-of-sight the sensor detects with.
    /// </summary>
    private bool IsSpotConfirmedEmpty(List<Entity<KsSensorComponent>> sensors, EntityUid targetGrid, MapId mapId, Vector2 worldPos)
    {
        foreach (var sensor in sensors)
        {
            var ev = new KsSensorPointVisibleEvent(sensor, targetGrid, mapId, worldPos);
            RaiseLocalEvent(sensor.Owner, ref ev);

            if (ev.Visible)
                return true;
        }

        return false;
    }
}
