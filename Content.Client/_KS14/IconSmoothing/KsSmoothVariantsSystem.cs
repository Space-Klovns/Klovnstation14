using Content.Client.IconSmoothing;
using Content.Shared._KS14.IconSmoothing;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.IconSmoothing;

/// <summary>
/// Sets the state base of <see cref="KsSmoothVariantsComponent"/> entities from the tile they are anchored to.
/// </summary>
public sealed partial class KsSmoothVariantsSystem : EntitySystem
{
    [Dependency] private IconSmoothSystem _iconSmoothSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<IconSmoothComponent> _iconSmoothQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsSmoothVariantsComponent> entity, ref ComponentStartup args)
        => Apply(entity);

    [SubscribeLocalEvent]
    private void OnAnchorChanged(Entity<KsSmoothVariantsComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (args.Anchored)
            Apply(entity);
    }

    // A wall unanchored, moved and anchored again within one tick reaches the client as a move alone.
    [SubscribeLocalEvent]
    private void OnMove(Entity<KsSmoothVariantsComponent> entity, ref MoveEvent args)
        => Apply(entity);

    private void Apply(Entity<KsSmoothVariantsComponent> entity)
    {
        var transformComponent = Transform(entity);
        if (!transformComponent.Anchored ||
            transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !_iconSmoothQuery.TryComp(entity, out var iconSmoothComponent) ||
            entity.Comp.Bases.Count == 0)
            return;

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        iconSmoothComponent.StateBase = entity.Comp.Bases[PickVariant(tile, entity.Comp.Bases.Count)];

        // Not SetStateBase, which would add a second set of corner layers over the first.
        _iconSmoothSystem.DirtyNeighbours(entity, iconSmoothComponent);
    }

    /// <summary>
    /// Which of <paramref name="count"/> variants a tile gets. The bits are mixed well, so that neighbouring tiles
    /// don't line up into stripes.
    /// </summary>
    public static int PickVariant(Vector2i tile, int count)
    {
        unchecked
        {
            var hash = (uint)tile.X * 0x9E3779B1u ^ (uint)tile.Y * 0x85EBCA77u;
            hash = (hash ^ (hash >> 16)) * 0x7FEB352Du;
            hash = (hash ^ (hash >> 15)) * 0x846CA68Bu;
            hash ^= hash >> 16;
            return (int)(hash % (uint)count);
        }
    }
}
