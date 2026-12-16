using Content.Shared.Construction.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Plumbing.LiquidPump;

public abstract partial class KsSharedLiquidPumpSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    private static readonly LocId AnchorNeedsGeyser = "ks-liquid-pump-anchor-needs-geyser";
    private static readonly LocId AlreadyOnGeyser = "ks-liquid-pump-already-on-geyser";

    // AnchorAttemptEvent is a by-value class event, which only the (uid, component, args) handler form accepts (RA0054).
    [SubscribeLocalEvent]
    private void OnAnchorAttempt(EntityUid uid, KsLiquidPumpComponent component, AnchorAttemptEvent args)
    {
        if (!TryFindGeyserOnTile(uid, out _))
        {
            args.FailMessage = AnchorNeedsGeyser;
            args.Cancel();
            return;
        }

        if (HasOtherAnchoredPumpOnTile(uid))
        {
            args.FailMessage = AlreadyOnGeyser;
            args.Cancel();
        }
    }

    private bool HasOtherAnchoredPumpOnTile(EntityUid uid)
    {
        var xform = Transform(uid);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        var intersecting = _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, tile, -0.05f, LookupFlags.Uncontained);
        foreach (var candidate in intersecting)
        {
            if (candidate == uid
                || TerminatingOrDeleted(candidate)
                || !HasComp<KsLiquidPumpComponent>(candidate))
                continue;

            if (Transform(candidate).Anchored)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Finds an anchored geyser on the same tile as <paramref name="uid"/>.
    /// </summary>
    protected bool TryFindGeyserOnTile(EntityUid uid, out EntityUid geyserUid)
    {
        geyserUid = EntityUid.Invalid;
        var xform = Transform(uid);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        return TryFindGeyserOnTile(gridUid, tile, out geyserUid);
    }

    /// <summary>
    ///     Finds an anchored geyser on the given grid tile.
    /// </summary>
    protected bool TryFindGeyserOnTile(EntityUid gridUid, Vector2i tileIndices, out EntityUid geyserUid)
    {
        geyserUid = EntityUid.Invalid;
        var intersecting = _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, tileIndices, -0.05f, LookupFlags.Uncontained);
        foreach (var candidate in intersecting)
        {
            if (!HasComp<KsGeyserComponent>(candidate) || !Transform(candidate).Anchored || TerminatingOrDeleted(candidate))
                continue;

            geyserUid = candidate;
            return true;
        }

        return false;
    }
}
