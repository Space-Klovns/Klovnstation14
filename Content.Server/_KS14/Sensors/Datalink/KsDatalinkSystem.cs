using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server._KS14.Sensors.Contacts;
using Content.Shared._KS14.Sensors;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Sensors.Datalink;

/// <summary>
///     The network between grids: each tick, what every transmitter sends and which receivers hear it. The machines
///         themselves, their windows and power draw are <see cref="KsDatalinkMachineSystem"/>'s.
/// </summary>
public sealed partial class KsDatalinkSystem : EntitySystem
{
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private KsSensorIntelSystem _intel = default!;
    [Dependency] private KsContactPoolSystem _contactPools = default!;

    [Dependency] private EntityQuery<PhysicsComponent> _physicsQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     Scratch: what is on the air this tick.
    /// </summary>
    private readonly List<Transmission> _transmissions = new();

    /// <summary>Transmitters each receiver heard last tick, for receiver UIs.</summary>
    private readonly Dictionary<EntityUid, int> _heardTransmitters = new();

    /// <summary>
    ///     Ally grids whose contact-relaying datalink each grid heard last tick: the
    ///         network whose coverage cones the sector map may draw. Gated on
    ///         <see cref="KsDatalinkTransmitterComponent.RelayContacts"/>, since a
    ///         self-report-only beacon shares its position, not its picture. Rebuilt
    ///         every datalink tick alongside <see cref="_heardTransmitters"/>.
    /// </summary>
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _coverageLinks = new();

    /// <summary>
    ///     Last tick's grids with <see cref="_coverageLinks"/>. One that lost them all needs a last push to clear the cones.
    /// </summary>
    private readonly HashSet<EntityUid> _prevLinkedGrids = new();

    /// <summary>How many transmitters the given receiver ingested from last tick.</summary>
    public int GetHeardCount(EntityUid receiver)
    {
        return _heardTransmitters.GetValueOrDefault(receiver);
    }

    /// <inheritdoc cref="_coverageLinks"/>
    public bool TryGetCoverageAllies(EntityUid gridUid, [NotNullWhen(true)] out HashSet<EntityUid>? allies)
    {
        return _coverageLinks.TryGetValue(gridUid, out allies);
    }

    /// <summary>
    ///     Called on the sensor tick, once the grids' own sensors have been filed.
    ///     What everyone sends is gathered BEFORE any of it is ingested, so
    ///         propagation is exactly one hop per tick and order-independent.
    /// </summary>
    public void Exchange(TimeSpan curTime)
    {
        _heardTransmitters.Clear();
        _coverageLinks.Clear();

        CollectTransmissions(curTime);

        var query = EntityQueryEnumerator<KsDatalinkReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (xform.GridUid is { } gridUid && receiver.Enabled && _power.IsPowered(uid))
                Receive((uid, receiver, xform), gridUid, curTime);
        }

        _transmissions.Clear();
        MarkLostCoverageLinks();
    }

    /// <summary>
    ///     Per-transmitter (not per-grid) so self-reports are attributed to
    ///         the transmitter actually reaching you, per frequency.
    /// </summary>
    private void CollectTransmissions(TimeSpan curTime)
    {
        _transmissions.Clear();

        var query = EntityQueryEnumerator<KsDatalinkTransmitterComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var transmitter, out var xform))
        {
            if (xform.GridUid is not { } gridUid)
                continue;

            // A power-independent beacon (IgnorePower) emits with no APC at all;
            // otherwise the transmitter needs power like any machine.
            if (!transmitter.Enabled || transmitter.PowerFraction <= 0f || (!transmitter.IgnorePower && !_power.IsPowered(uid)))
                continue;

            // A transmitter with nothing to say (e.g. AnnounceSelf off with an empty
            // pool, or RelayContacts off and no self-report) broadcasts an empty
            // snapshot. Skip it so a silent config never counts as "heard" by a receiver.
            var snapshot = BuildSnapshot(gridUid, (uid, transmitter), curTime);
            if (snapshot.Count > 0)
                _transmissions.Add(new Transmission(transmitter, gridUid, xform.MapID, _transform.GetWorldPosition(xform), snapshot));
        }
    }

    private void Receive(Entity<KsDatalinkReceiverComponent, TransformComponent> receiver, EntityUid gridUid, TimeSpan curTime)
    {
        var position = _transform.GetWorldPosition(receiver.Comp2);
        var heard = 0;

        foreach (var transmission in _transmissions)
        {
            if (transmission.Grid == gridUid || !Reaches(transmission, receiver.Comp1.Frequency, receiver.Comp2.MapID, position))
                continue;

            heard++;
            var pool = EnsureComp<KsSensorContactPoolComponent>(gridUid);
            _contactPools.Ingest(pool, gridUid, transmission.Snapshot, transmission.Transmitter.HopLimit, curTime);

            // A pure repeater (AnnounceSelf off) withholds its own position from
            // the network, and its coverage cones would hand that exact position
            // (apex = the mount) plus facing to every listener, so cones relay only
            // when the transmitter announces itself too.
            if (!transmission.Transmitter.RelayContacts || !transmission.Transmitter.AnnounceSelf)
                continue;

            _coverageLinks.GetOrNew(gridUid).Add(transmission.Grid);

            // The cones are drawn in the receiver's frame, so they move whenever the ally does. Its position report
            // has marked the pool already, but not one that may travel no hops.
            _contactPools.MarkChanged(gridUid);
        }

        if (heard > 0)
            _heardTransmitters[receiver.Owner] = heard;
    }

    private static bool Reaches(Transmission transmission, int frequency, MapId mapId, Vector2 position)
    {
        var transmitter = transmission.Transmitter;

        // A public beacon (BroadcastAllFrequencies) is heard on every
        // channel; otherwise the receiver must be tuned to its frequency.
        if (!transmitter.BroadcastAllFrequencies && transmitter.Frequency != frequency)
            return false;

        if (transmission.MapId != mapId)
            return false;

        // A sector-wide beacon (UnlimitedRange) skips distance falloff
        // entirely; otherwise reach is MaxRange scaled by the power slider.
        var range = transmitter.MaxRange * transmitter.PowerFraction;
        return transmitter.UnlimitedRange || (transmission.Position - position).LengthSquared() <= range * range;
    }

    private void MarkLostCoverageLinks()
    {
        foreach (var gridUid in _prevLinkedGrids)
        {
            if (!_coverageLinks.ContainsKey(gridUid))
                _contactPools.MarkChanged(gridUid);
        }

        _prevLinkedGrids.Clear();
        _prevLinkedGrids.UnionWith(_coverageLinks.Keys);
    }

    /// <summary>
    ///     What a grid tells the world: its full pool (live + memory) plus a self-report,
    ///         because being in a network reveals you to your network.
    /// </summary>
    private List<KsContactRecord> BuildSnapshot(EntityUid gridUid, Entity<KsDatalinkTransmitterComponent> transmitter, TimeSpan curTime)
    {
        var snapshot = new List<KsContactRecord>();

        // Relay what we know about OTHER grids only when configured to; a pure
        // position beacon (RelayContacts false) forwards none of its own pool.
        if (transmitter.Comp.RelayContacts && TryComp<KsSensorContactPoolComponent>(gridUid, out var pool))
            AddRelayedContacts(snapshot, pool, transmitter.Comp.RevealName ? null : GetNetEntity(gridUid));

        // Announce our own grid only when configured to; a pure relay/repeater
        // (AnnounceSelf false) forwards allies' tracks but never reveals itself.
        if (transmitter.Comp.AnnounceSelf
            && _physicsQuery.TryGetComponent(gridUid, out var physics)
            && _gridQuery.TryGetComponent(gridUid, out var grid))
            snapshot.Add(BuildSelfReport((gridUid, grid, physics), transmitter, curTime));

        return snapshot;
    }

    private void AddRelayedContacts(List<KsContactRecord> snapshot, KsSensorContactPoolComponent pool, NetEntity? hiddenGridNetEntity)
    {
        foreach (var record in pool.Contacts.Values)
        {
            // Nor one our own sensors confirmed gone: we don't relay intel we have
            // personally disproven.
            if (Deleted(record.TargetGrid) || record.IsTombstoned)
                continue;

            var relayed = record.Clone();
            if (hiddenGridNetEntity is { } gridNetEntity)
                HideSourceGridName(relayed, gridNetEntity);

            snapshot.Add(relayed);
        }
    }

    private KsContactRecord BuildSelfReport(Entity<MapGridComponent, PhysicsComponent> grid, Entity<KsDatalinkTransmitterComponent> transmitter, TimeSpan curTime)
    {
        var (worldPos, worldRot) = _transform.GetWorldPositionRotation(grid.Owner);

        var selfRecord = new KsContactRecord
        {
            TargetGrid = grid.Owner,
            TargetNet = GetNetEntity(grid.Owner),
            MapId = Transform(grid.Owner).MapID,
            WorldPosition = worldPos + worldRot.RotateVec(grid.Comp2.LocalCenter),
            Rotation = worldRot,
            LinearVelocity = grid.Comp2.LinearVelocity,
            Static = grid.Comp2.BodyType == Robust.Shared.Physics.BodyType.Static,
            LocalBounds = grid.Comp1.LocalAABB,
            LocalCenter = grid.Comp2.LocalCenter,
            LastSeen = curTime,
        };

        var selfSource = new KsSourceRecord
        {
            Sensor = transmitter.Owner,
            SensorNet = GetNetEntity(transmitter.Owner),
            SensorName = _contactPools.GetSensorName(transmitter.Owner),
            SourceGridNet = GetNetEntity(grid.Owner),
            SourceGridName = transmitter.Comp.RevealName ? Name(grid.Owner) : null,
            Hops = 0,
            LastSeen = curTime,
            // How the self-report renders on allied consoles: a full announce
            // is a crisp Outline silhouette, an anonymous beacon a Blip dot.
            RenderMode = transmitter.Comp.SelfRenderMode,
            // An ally announcing itself over datalink is perfect knowledge:
            // filed as the top (visual) tier so it renders crisp, then tinted
            // as an ally by the client's self-report check. Exact for the same
            // reason: a ship knows exactly where it is.
            Type = KsSensorType.VisualSearch,
            Quality = KsPositionQuality.Exact,
            // Carry the grid's name only when configured to; otherwise an
            // anonymous outline at the transmitter's position.
            Name = transmitter.Comp.RevealName ? Name(grid.Owner) : null,
            // Convey everything a sensor would: a receiver-only grid should
            // learn the transmitting ship's size/mass/top speed, not just its
            // position and outline. Same evaluator the shipboard sensors use.
            Intel = _intel.Evaluate(transmitter.Comp.Intel, grid.Owner, grid.Comp2, grid.Comp1),
            // Ungated, unlike a sensor's: a ship reporting its own motion is
            // perfect knowledge, so there is nothing to hide from itself.
            LinearVelocity = grid.Comp2.LinearVelocity,
        };

        selfRecord.Sources[transmitter.Owner] = selfSource;

        // A silent transmitter still teaches allies its own sticky intel, so a
        // receiver that later loses the relay keeps the ship's last-known readout.
        _contactPools.LearnIntel(selfRecord, selfSource.Intel, curTime, selfSource.Name);

        return selfRecord;
    }

    /// <summary>
    ///     Takes a grid's name off everything its own sensors saw, for a transmitter that keeps the name to itself.
    /// </summary>
    private static void HideSourceGridName(KsContactRecord record, NetEntity gridNetEntity)
    {
        foreach (var (sensorUid, source) in record.Sources.ToArray())
        {
            if (source.SourceGridNet == gridNetEntity)
                record.Sources[sensorUid] = source with { SourceGridName = null };
        }
    }

    /// <summary>
    ///     What one transmitter sends this tick, and from where.
    /// </summary>
    private readonly record struct Transmission(
        KsDatalinkTransmitterComponent Transmitter,
        EntityUid Grid,
        MapId MapId,
        Vector2 Position,
        List<KsContactRecord> Snapshot);
}
