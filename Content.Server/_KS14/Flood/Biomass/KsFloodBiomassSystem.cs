using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared.Maps;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Removes Flood structures that lost the floor under them.
/// </summary>
public sealed partial class KsFloodBiomassSystem : EntitySystem
{
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<KsFloodBiomassComponent> _biomassQuery = default!;

    // A structure that seems to have lost its support is only removed if it still has none a tick later. That lets
    // its transform and grid settle.
    private HashSet<EntityUid> _unsupported = new();
    private HashSet<EntityUid> _recheck = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        foreach (var uid in _recheck)
        {
            if (!TerminatingOrDeleted(uid) && !IsSupported(uid))
                QueueDel(uid);
        }

        _recheck.Clear();
        (_unsupported, _recheck) = (_recheck, _unsupported);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodBiomassComponent> entity, ref MapInitEvent args)
    {
        // Placed on nothing, so there is nothing to settle: dying now keeps a client from ever holding it.
        if (!IsSupported(entity))
            QueueDel(entity);
    }

    /// <summary>
    /// Whether a structure stands on a floor, anchored to it unless it lies loose.
    /// </summary>
    private bool IsSupported(EntityUid uid)
        => _biomassQuery.TryComp(uid, out var biomassComponent) && biomassComponent.Loose
            ? _tileSystem.IsOnFloor(uid)
            : _tileSystem.IsAnchoredToFloor(uid);

    // A grid that splits, or goes away, moves loose structures without unanchoring anything.
    [SubscribeLocalEvent]
    private void OnParentChanged(Entity<KsFloodBiomassComponent> entity, ref EntParentChangedMessage args)
    {
        if (entity.Comp.Loose)
            CheckLater(entity);
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsFloodBiomassComponent> entity, ref AnchorStateChangedEvent args)
    {
        // A grid that splits takes its structures off one grid and anchors them to the other.
        if (!args.Anchored && !args.Reanchoring)
            CheckLater(entity);
    }

    [SubscribeLocalEvent]
    private void OnTileChanged(ref TileChangedEvent args)
    {
        var emptied = false;
        foreach (var change in args.Changes)
        {
            if (!change.NewTile.IsEmpty && !_turfSystem.IsSpace(change.NewTile))
                continue;

            foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(args.Entity, change.GridIndices))
            {
                if (_biomassQuery.HasComp(anchoredUid))
                    CheckLater(anchoredUid);
            }

            emptied = true;
        }

        if (emptied)
            CheckLooseLater(args.Entity);
    }

    /// <summary>
    /// Loose structures are not anchored, so no tile lists them.
    /// </summary>
    private void CheckLooseLater(EntityUid gridUid)
    {
        var query = AllEntityQuery<KsFloodBiomassComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var biomassComponent, out var transformComponent))
        {
            if (biomassComponent.Loose && transformComponent.ParentUid == gridUid)
                CheckLater(uid);
        }
    }

    private void CheckLater(EntityUid uid)
    {
        // A map that is being edited keeps its structures. OnMapInit checks them once it is played.
        if (!TerminatingOrDeleted(uid) && LifeStage(uid) >= EntityLifeStage.MapInitialized)
            _unsupported.Add(uid);
    }
}
