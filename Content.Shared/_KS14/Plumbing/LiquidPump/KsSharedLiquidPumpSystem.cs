using Content.Shared.Construction.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Plumbing.LiquidPump;

public abstract partial class KsSharedLiquidPumpSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;

    private static readonly LocId AnchorNeedsSource = "ks-liquid-pump-anchor-needs-source";
    private static readonly LocId AlreadyOnSource = "ks-liquid-pump-already-on-source";

    // AnchorAttemptEvent is a by-value class event, which only the (uid, component, args) handler form accepts (RA0054).
    [SubscribeLocalEvent]
    private void OnAnchorAttempt(EntityUid uid, KsLiquidPumpComponent component, AnchorAttemptEvent args)
    {
        if (!TryFindSourceOnTile(uid, component.SourceWhitelist, out _))
        {
            args.FailMessage = AnchorNeedsSource;
            args.Cancel();
            return;
        }

        if (HasOtherAnchoredPumpOnTile(uid))
        {
            args.FailMessage = AlreadyOnSource;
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

    protected bool IsValidSource(EntityWhitelist whitelist, EntityUid uid)
    {
        return _whitelistSystem.IsValid(whitelist, uid);
    }

    /// <summary>
    ///     Finds an anchored liquid source matching the whitelist on the same tile as <paramref name="uid"/>.
    /// </summary>
    protected bool TryFindSourceOnTile(EntityUid uid, EntityWhitelist whitelist, out EntityUid sourceUid)
    {
        sourceUid = EntityUid.Invalid;
        var xform = Transform(uid);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _mapSystem.TileIndicesFor(gridUid, grid, xform.Coordinates);
        return TryFindSourceOnTile(gridUid, tile, whitelist, out sourceUid);
    }

    /// <summary>
    ///     Finds an anchored liquid source matching the whitelist on the given grid tile.
    /// </summary>
    protected bool TryFindSourceOnTile(EntityUid gridUid, Vector2i tileIndices, EntityWhitelist whitelist, out EntityUid sourceUid)
    {
        sourceUid = EntityUid.Invalid;
        var intersecting = _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, tileIndices, -0.05f, LookupFlags.Uncontained);
        foreach (var candidate in intersecting)
        {
            if (!_whitelistSystem.IsValid(whitelist, candidate) || !Transform(candidate).Anchored || TerminatingOrDeleted(candidate))
                continue;

            sourceUid = candidate;
            return true;
        }

        return false;
    }
}
