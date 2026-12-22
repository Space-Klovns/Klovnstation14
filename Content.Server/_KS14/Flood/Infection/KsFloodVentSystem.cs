using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Lets forms crawl between vents of one pipe network. The server owns both the topology check and the final
/// movement; clients see the normal do-after progress.
/// </summary>
public sealed partial class KsFloodVentSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NavMapSystem _navMapSystem = default!;
    [Dependency] private NodeContainerSystem _nodeContainerSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private WeldableSystem _weldableSystem = default!;
    [Dependency] private EntityQuery<GasVentPumpComponent> _ventQuery = default!;
    [Dependency] private EntityQuery<KsFloodInfectorComponent> _infectorQuery = default!;
    [Dependency] private EntityQuery<KsFloodVentCrawlerComponent> _crawlerQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly VerbCategory VentCategory = new("ks-flood-vent-category", null);

    // Offer only outlets on the same live pipe network.
    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<GasVentPumpComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var userUid = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanEnter(userUid, entity) ||
            !_nodeContainerSystem.TryGetNode(entity.Owner, entity.Comp.Inlet, out PipeNode? pipe) ||
            pipe.NodeGroup is not { Remaking: false } network ||
            Transform(entity).GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        var entryPosition = _transformSystem.GetWorldPosition(entity);
        var shown = new HashSet<EntityUid>();
        foreach (var node in network.Nodes)
        {
            var exitUid = node.Owner;
            if (!shown.Add(exitUid) || !TryGetExit(entity, exitUid, out var destination))
                continue;

            var exitCoordinates = _transformSystem.ToMapCoordinates(destination);
            var distance = (int)MathF.Round((exitCoordinates.Position - entryPosition).Length());
            args.Verbs.Add(new AlternativeVerb
            {
                Category = VentCategory,
                Text = Loc.GetString("ks-flood-vent",
                    ("location", _navMapSystem.GetNearestBeaconString(exitCoordinates, onlyName: true)),
                    ("distance", distance)),
                // The nearest first. The icon also keeps apart outlets whose names and distances match.
                Priority = -distance,
                IconEntity = GetNetEntity(exitUid),
                Act = () => TryStartTravel(userUid, entity, exitUid),
            });
        }
    }

    [SubscribeLocalEvent]
    private void OnTravelDoAfter(Entity<KsFloodVentCrawlerComponent> entity, ref KsFloodVentTravelDoAfterEvent args)
    {
        var exit = entity.Comp.Exit;
        entity.Comp.Exit = null;
        if (args.Handled || args.Cancelled || args.User != entity.Owner || args.Target is not { } entryUid ||
            exit is not { } exitUid || !CanEnter(entity.AsNullable(), entryUid) ||
            !TryGetExit(entryUid, exitUid, out var destination))
            return;

        args.Handled = true;
        _transformSystem.SetCoordinates(entity, destination);
    }

    /// <summary>
    /// Starts the crawl from one vent to another. The crawler stays at the entrance until it is over, so moving or
    /// taking damage interrupts it, and another request cannot produce a second teleport.
    /// </summary>
    public bool TryStartTravel(Entity<KsFloodVentCrawlerComponent?> entity, EntityUid entryUid, EntityUid exitUid)
    {
        if (!_crawlerQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            !CanEnter(entity, entryUid) || !TryGetExit(entryUid, exitUid, out _))
            return false;

        // An instant do-after finishes before TryStartDoAfter returns, so the exit has to be set first.
        // A refused request must leave the exit of the crawl already under way.
        var previousExit = entity.Comp.Exit;
        entity.Comp.Exit = exitUid;
        if (_doAfterSystem.TryStartDoAfter(new DoAfterArgs(
            EntityManager,
            entity,
            entity.Comp.TravelTime,
            new KsFloodVentTravelDoAfterEvent(),
            entity,
            target: entryUid)
        {
            NeedHand = false,
            BreakOnMove = true,
            BreakOnDamage = true,
            CancelDuplicate = false,
            DuplicateCondition = DuplicateConditions.SameEvent,
        }))
            return true;

        entity.Comp.Exit = previousExit;
        return false;
    }

    private bool CanEnter(Entity<KsFloodVentCrawlerComponent?> entity, EntityUid ventUid)
    {
        return _crawlerQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) && IsOpenVent(ventUid) &&
               !TerminatingOrDeleted(entity) && !EntityManager.IsQueuedForDeletion(entity) &&
               _mobStateSystem.IsAlive(entity) && !_buckleSystem.IsBuckled(entity) &&
               !_containerSystem.IsEntityOrParentInContainer(entity) &&
               !(_infectorQuery.TryComp(entity, out var infectorComponent) && infectorComponent.Host != null) &&
               _actionBlockerSystem.CanInteract(entity, ventUid) &&
               _interactionSystem.InRangeUnobstructed(entity.Owner, ventUid, entity.Comp.EnterRange);
    }

    private bool IsOpenVent(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) && _ventQuery.HasComp(uid) &&
           Transform(uid).Anchored && !_weldableSystem.IsWelded(uid);

    private bool TryGetExit(EntityUid entryUid, EntityUid exitUid, out EntityCoordinates destination)
    {
        destination = default;
        if (!AreConnected(entryUid, exitUid) ||
            Transform(entryUid).GridUid is not { } gridUid || Transform(exitUid).GridUid != gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, Transform(exitUid).Coordinates);
        if (!_mapSystem.TryGetTileRef(gridUid, gridComponent, tile, out var tileRef) || tileRef.Tile.IsEmpty ||
            _turfSystem.IsSpace(tileRef) || _turfSystem.IsTileBlocked(tileRef, CollisionGroup.SmallMobMask))
            return false;

        destination = _mapSystem.GridTileToLocal(gridUid, gridComponent, tile);
        return true;
    }

    private bool AreConnected(EntityUid entryUid, EntityUid exitUid)
    {
        return entryUid != exitUid && IsOpenVent(entryUid) && IsOpenVent(exitUid) &&
               _nodeContainerSystem.TryGetNode(entryUid, _ventQuery.Comp(entryUid).Inlet, out PipeNode? entryPipe) &&
               _nodeContainerSystem.TryGetNode(exitUid, _ventQuery.Comp(exitUid).Inlet, out PipeNode? exitPipe) &&
               entryPipe.NodeGroup is { Remaking: false } network && exitPipe.NodeGroup == network;
    }
}
