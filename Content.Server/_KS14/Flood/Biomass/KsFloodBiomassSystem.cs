using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Removes Flood structures that lost the floor under them.
/// </summary>
public sealed partial class KsFloodBiomassSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<KsFloodBiomassComponent> _biomassQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    /// Whether a structure is anchored to a floor. One that is not dies.
    /// </summary>
    public bool IsSupported(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        return transformComponent.Anchored && transformComponent.GridUid is { } gridUid &&
               _gridQuery.TryComp(gridUid, out var gridComponent) &&
               _mapSystem.TryGetTileRef(gridUid, gridComponent, transformComponent.Coordinates, out var tileRef) &&
               !tileRef.Tile.IsEmpty && !_turfSystem.IsSpace(tileRef);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodBiomassComponent> entity, ref MapInitEvent args)
    {
        if (!IsSupported(entity))
            QueueDel(entity);
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsFloodBiomassComponent> entity, ref AnchorStateChangedEvent args)
    {
        // A grid that splits takes its structures off one grid and anchors them to the other.
        if (!args.Anchored && !args.Reanchoring)
            Remove(entity);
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
                    Remove(anchoredUid);
            }
        }
    }

    private void Remove(EntityUid uid)
    {
        // A map that is being edited keeps its structures. OnMapInit checks them once it is played.
        if (!TerminatingOrDeleted(uid) && LifeStage(uid) >= EntityLifeStage.MapInitialized)
            QueueDel(uid);
    }
}
