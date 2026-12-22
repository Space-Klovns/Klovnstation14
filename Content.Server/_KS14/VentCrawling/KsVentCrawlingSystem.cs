using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.VentCrawling;
using Content.Shared.Actions;
using Content.Shared.Maps;
using Content.Shared.Mobs;
using Content.Shared.Physics;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// Puts crawlers into the pipes and takes them out, and keeps the map they were sent true to the pipes.
/// </summary>
public sealed partial class KsVentCrawlingSystem : KsSharedVentCrawlingSystem
{
    [Dependency] private KsVentTopologySystem _topologySystem = default!;
    [Dependency] private NodeContainerSystem _nodeContainerSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<KsVentTravellerComponent> _travellerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly EntProtoId HolderPrototype = "KsVentHolder";
    private static readonly EntProtoId LeaveActionPrototype = "KsActionVentLeave";

    /// <summary>
    /// How many tiles away someone may be put when there is no room above them.
    /// </summary>
    private const int EjectRange = 3;

    private int _lastRevision;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Asking each crawler's network costs less than hearing of every pipe that changes, and it also tells of a
        // pipe that was deleted on its own, which nothing is raised for.
        var query = EntityQueryEnumerator<KsVentTravellerComponent, KsVentCrawlingComponent, KsVentMapComponent>();
        while (query.MoveNext(out var uid, out var travellerComponent, out var crawlingComponent, out var mapComponent))
        {
            if (travellerComponent.LifeStage <= ComponentLifeStage.Running && travellerComponent.Net is { Group.Removed: true } net)
                Remap((uid, travellerComponent, crawlingComponent, mapComponent), net);
        }
    }

    /// <summary>
    /// Puts a crawler straight into the pipes behind an opening.
    /// </summary>
    public bool TryEnter(EntityUid uid, EntityUid openingUid)
    {
        if (_travellerQuery.HasComp(uid) || !OpeningQuery.TryComp(openingUid, out var openingComponent) ||
            !CrawlerQuery.TryComp(uid, out var crawlerComponent) ||
            !_nodeContainerSystem.TryGetNode(openingUid, openingComponent.Node, out PipeNode? pipe) ||
            !_topologySystem.TryBuild(pipe, out var net))
            return false;

        // It has to lead somewhere.
        if (net.Outlets.Count < 2 || !net.TryLocate(pipe, Transform(openingUid).LocalPosition, out var location))
        {
            PopupSystem.PopupEntity(KsPopupMessage.Create("ks-vent-popup-dead-end"), openingUid, uid);
            return false;
        }

        var holderUid = Spawn(HolderPrototype, Transform(openingUid).Coordinates);
        if (!ContainerSystem.TryGetContainer(holderUid, KsVentHolderComponent.ContainerId, out var container) ||
            !ContainerSystem.Insert(uid, container))
        {
            Del(holderUid);
            return false;
        }

        var travellerComponent = AddComp<KsVentTravellerComponent>(uid);
        travellerComponent.HolderUid = holderUid;
        var crawlingComponent = EnsureComp<KsVentCrawlingComponent>(uid);
        crawlingComponent.Speed = crawlerComponent.Speed;
        SetNet((uid, travellerComponent, EnsureComp<KsVentMapComponent>(uid)), net);
        SetRoute((uid, crawlingComponent), location, new List<int>(), null);
        _actionsSystem.AddAction(uid, ref travellerComponent.LeaveActionUid, LeaveActionPrototype);
        return true;
    }

    /// <summary>
    /// Takes someone out of the pipes, onto the nearest tile with room for them.
    /// </summary>
    public void Eject(EntityUid uid)
        => RemComp<KsVentTravellerComponent>(uid);

    public override bool TryStartLeaving(Entity<KsVentCrawlingComponent?, KsVentMapComponent?> entity)
    {
        if (!base.TryStartLeaving(entity))
            return false;

        // At the place, as nobody outside is sent what is played from inside the pipes.
        if (CrawlerQuery.TryComp(entity, out var crawlerComponent))
            _audioSystem.PlayPvs(crawlerComponent.LeaveSound, GetCoordinatesAbove(entity));
        return true;
    }

    /// <summary>
    /// The place on the grid above someone who is in the pipes.
    /// </summary>
    public EntityCoordinates GetCoordinatesAbove(EntityUid uid)
        => Transform(Transform(uid).ParentUid).Coordinates;

    protected override void FinishEntering(Entity<KsVentCrawlerComponent> entity, EntityUid openingUid)
        => TryEnter(entity, openingUid);

    protected override void FinishLeaving(Entity<KsVentCrawlingComponent> entity)
    {
        if (!_travellerQuery.TryComp(entity, out var travellerComponent) || travellerComponent.HolderUid is not { } holderUid ||
            !CrawlerQuery.TryComp(entity, out var crawlerComponent) ||
            // Nobody is there to choose another way out for an unattended one, which is put beside it instead.
            !HasComp<KsVentUnattendedComponent>(entity) && !TryGetOpenTile(holderUid, crawlerComponent.ExitMask, range: 0, out _))
        {
            PopupSystem.PopupEntity(KsPopupMessage.Create("ks-vent-popup-blocked"), entity, entity);
            return;
        }

        Eject(entity);
    }

    private void Remap(Entity<KsVentTravellerComponent, KsVentCrawlingComponent, KsVentMapComponent> entity, KsVentNet oldNet)
    {
        var (uid, travellerComponent, crawlingComponent, mapComponent) = entity;
        var oldLocation = GetLocation((uid, crawlingComponent, mapComponent), out _);
        var pipe = oldNet.GetPipe(oldLocation, out var oldPipePosition);

        // The pipe they are in may be about to join another network.
        if (pipe is { Deleting: false, NodeGroup: { Remaking: true } })
            return;

        if (!_topologySystem.TryBuild(pipe, out var net) ||
            // Measured from the pipe, as a grid that splits off has coordinates of its own.
            !net.TryLocate(pipe,
                Transform(pipe.Owner).LocalPosition + oldNet.Topology.GetPosition(oldLocation) - oldPipePosition,
                out var location))
        {
            RemCompDeferred<KsVentTravellerComponent>(uid);
            return;
        }

        EntityUid? destinationUid = crawlingComponent.Destination is { } destination ? oldNet.Outlets[destination].Uid : null;
        SetNet((uid, travellerComponent, mapComponent), net);

        var path = new List<int>();
        var outlet = net.Outlets.FindIndex(other => other.Uid == destinationUid);
        if (outlet < 0 || !net.Topology.TryFindPath(location, net.Outlets[outlet].Vertex, path))
            SetRoute((uid, crawlingComponent), location, new List<int>(), null);
        else
            SetRoute((uid, crawlingComponent), location, path, outlet);
    }

    private void SetNet(Entity<KsVentTravellerComponent, KsVentMapComponent> entity, KsVentNet net)
    {
        entity.Comp1.Net = net;
        entity.Comp2.Topology = net.Topology;
        entity.Comp2.Revision = ++_lastRevision;
        RefreshOutlets(entity);
    }

    private void RefreshOutlets(Entity<KsVentTravellerComponent, KsVentMapComponent> entity)
    {
        entity.Comp2.Outlets.Clear();
        foreach (var (outletUid, vertex) in entity.Comp1.Net!.Outlets)
            entity.Comp2.Outlets.Add(new KsVentOutlet(vertex, IsOpen(outletUid)));

        Dirty(entity.Owner, entity.Comp2);
    }

    [SubscribeLocalEvent]
    private void OnWeldableChanged(Entity<KsVentOpeningComponent> entity, ref WeldableChangedEvent args)
    {
        var query = EntityQueryEnumerator<KsVentTravellerComponent, KsVentMapComponent>();
        while (query.MoveNext(out var uid, out var travellerComponent, out var mapComponent))
        {
            if (travellerComponent.Net?.Outlets.Exists(outlet => outlet.Uid == entity.Owner) == true)
                RefreshOutlets((uid, travellerComponent, mapComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnMobStateChanged(Entity<KsVentTravellerComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Eject(entity);
    }

    [SubscribeLocalEvent]
    private void OnCrawlerShutdown(Entity<KsVentCrawlerComponent> entity, ref ComponentShutdown args)
        => Eject(entity);

    // Something else took them out.
    [SubscribeLocalEvent]
    private void OnGotRemoved(Entity<KsVentTravellerComponent> entity, ref EntGotRemovedFromContainerMessage args)
    {
        if (args.Container.Owner == entity.Comp.HolderUid && entity.Comp.LifeStage <= ComponentLifeStage.Running)
            Eject(entity);
    }

    // Deleting a holder must not delete who is in it. They are only marked for it after this event.
    [SubscribeLocalEvent]
    private void OnHolderTerminating(Entity<KsVentHolderComponent> entity, ref EntityTerminatingEvent args)
    {
        if (TerminatingOrDeleted(Transform(entity).ParentUid) ||
            !ContainerSystem.TryGetContainer(entity, KsVentHolderComponent.ContainerId, out var container))
            return;

        foreach (var uid in new List<EntityUid>(container.ContainedEntities))
            Eject(uid);
    }

    [SubscribeLocalEvent]
    private void OnTravellerShutdown(Entity<KsVentTravellerComponent> entity, ref ComponentShutdown args)
    {
        var holderUid = entity.Comp.HolderUid;
        if (!Terminating(entity))
        {
            _actionsSystem.RemoveAction(entity.Owner, entity.Comp.LeaveActionUid);
            QueueDel(entity.Comp.LeaveActionUid);
            RemCompDeferred<KsVentCrawlingComponent>(entity);
            RemCompDeferred<KsVentMapComponent>(entity);

            if (holderUid != null &&
                ContainerSystem.TryGetContainer(holderUid.Value, KsVentHolderComponent.ContainerId, out var container) &&
                container.Contains(entity))
            {
                var mask = CrawlerQuery.CompOrNull(entity)?.ExitMask ?? CollisionGroup.SmallMobMask;
                if (!TryGetOpenTile(holderUid.Value, mask, EjectRange, out var destination))
                    destination = Transform(holderUid.Value).Coordinates;

                ContainerSystem.Remove(entity.Owner, container, force: true, destination: destination);
            }
        }

        if (holderUid != null && !TerminatingOrDeleted(holderUid.Value))
            QueueDel(holderUid.Value);
    }

    /// <summary>
    /// The nearest tile, counted from the one something is on, that has a floor and nothing in the way.
    /// </summary>
    private bool TryGetOpenTile(EntityUid uid, CollisionGroup mask, int range, out EntityCoordinates coordinates)
    {
        coordinates = default;
        if (Transform(uid).GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var origin = _mapSystem.TileIndicesFor(gridUid, gridComponent, Transform(uid).Coordinates);
        var best = int.MaxValue;
        for (var x = -range; x <= range; x++)
        {
            for (var y = -range; y <= range; y++)
            {
                var tile = origin + new Vector2i(x, y);
                var distance = x * x + y * y;
                if (distance >= best || !_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef) ||
                    tileRef.Tile.IsEmpty || _turfSystem.IsTileBlocked(tileRef, mask))
                    continue;

                best = distance;
                coordinates = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
            }
        }

        return best < int.MaxValue;
    }

}
