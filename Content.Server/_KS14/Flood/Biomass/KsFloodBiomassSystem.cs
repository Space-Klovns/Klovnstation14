using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;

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
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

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

    /// <summary>
    /// Whether a structure is anchored to a floor. One that is not dies.
    /// </summary>
    public bool IsSupported(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        return transformComponent.Anchored && transformComponent.GridUid is { } gridUid &&
               _gridQuery.TryComp(gridUid, out var gridComponent) &&
               _tileSystem.TryGetSolidTile((gridUid, gridComponent), transformComponent.Coordinates, out _);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodBiomassComponent> entity, ref MapInitEvent args)
    {
        // Placed on nothing, so there is nothing to settle: dying now keeps a client from ever holding it.
        if (!IsSupported(entity))
            QueueDel(entity);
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
        foreach (var change in args.Changes)
        {
            if (!change.NewTile.IsEmpty && !_turfSystem.IsSpace(change.NewTile))
                continue;

            foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(args.Entity, change.GridIndices))
            {
                if (_biomassQuery.HasComp(anchoredUid))
                    CheckLater(anchoredUid);
            }
        }
    }

    private void CheckLater(EntityUid uid)
    {
        // A map that is being edited keeps its structures. OnMapInit checks them once it is played.
        if (!TerminatingOrDeleted(uid) && LifeStage(uid) >= EntityLifeStage.MapInitialized)
            _unsupported.Add(uid);
    }
}
