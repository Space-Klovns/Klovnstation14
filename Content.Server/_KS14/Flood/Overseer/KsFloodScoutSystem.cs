using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Station.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodScoutSystem : KsSharedFloodScoutSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private readonly HashSet<Entity<MobStateComponent>> _exposureCandidates = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<KsFloodScoutComponent>();
        while (query.MoveNext(out var uid, out var scoutComponent))
        {
            if (HasComp<ActorComponent>(uid))
            {
                scoutComponent.AbandonAt = null;
                UpdatePlacementDeadline((uid, scoutComponent));
            }
            else if ((scoutComponent.AbandonAt ??= _gameTiming.CurTime + scoutComponent.AbandonDelay) <= _gameTiming.CurTime)
                QueueDel(uid);
        }
    }

    // Runs from when a player first has the scout, and leaving and coming back does not restart it.
    private void UpdatePlacementDeadline(Entity<KsFloodScoutComponent> entity)
    {
        var deadline = entity.Comp.PlaceBy ??= _gameTiming.CurTime + entity.Comp.PlaceTime;
        var remaining = deadline - _gameTiming.CurTime;
        if (remaining <= TimeSpan.Zero)
        {
            QueueDel(entity);
            return;
        }

        if (entity.Comp.PlaceWarned || remaining > entity.Comp.PlaceWarningTime)
            return;

        entity.Comp.PlaceWarned = true;
        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-flood-place-deadline", ("seconds", (int)Math.Ceiling(remaining.TotalSeconds))),
            entity,
            entity,
            PopupType.LargeCaution);
    }

    protected override bool PlaceOverseer(Entity<KsFloodScoutComponent> entity)
    {
        var uid = entity.Owner;
        if (!HasComp<ActorComponent>(uid) || !_mindSystem.TryGetMind(uid, out var mindUid, out var mindComponent))
            return false;

        var refusal = GetPlaceRefusal(entity, out var grid, out var tile);
        // Laying the carpet changes the floor, so it only happens once nothing else stands in the way.
        if (refusal == null && !_carpetSystem.IsOnCarpet(uid) &&
            !_buildingSystem.TryBuild(uid, KsSharedFloodCarpetSystem.CarpetPrototype))
            refusal = KsPopupMessage.Create("ks-flood-blocked");

        if (refusal is { } reason)
        {
            _formSystem.Refuse(uid, reason);
            return false;
        }

        var bodyUid = SpawnAtPosition(entity.Comp.OverseerPrototype, _mapSystem.GridTileToLocal(grid, grid, tile));
        _mindSystem.TransferTo(mindUid, bodyUid, mind: mindComponent);
        QueueDel(uid);
        return true;
    }

    /// <summary>
    /// Why the scout cannot become the overseer where it is, or null if it can.
    /// </summary>
    /// <param name="entity">The scout.</param>
    /// <param name="grid">The station grid it is on, if there is no refusal.</param>
    /// <param name="tile">The tile it is on, if there is no refusal.</param>
    private KsPopupMessage? GetPlaceRefusal(Entity<KsFloodScoutComponent> entity, out Entity<MapGridComponent> grid, out Vector2i tile)
    {
        grid = default;
        tile = default;
        if (!_leadershipSystem.CanLead(entity.Owner))
            return KsPopupMessage.Create("ks-flood-reserved");

        var transformComponent = Transform(entity);
        if (transformComponent.GridUid is not { } gridUid || !HasComp<StationMemberComponent>(gridUid) ||
            !TryComp<MapGridComponent>(gridUid, out var gridComponent))
            return KsPopupMessage.Create("ks-flood-blocked");

        grid = (gridUid, gridComponent);
        tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        if (!_tileSystem.IsOpenTile(grid, tile, CollisionGroup.MobMask))
            return KsPopupMessage.Create("ks-flood-blocked");

        return IsExposed(entity) ? KsPopupMessage.Create("ks-flood-exposed") : null;
    }

    /// <summary>
    /// Whether any crew member is close enough, or has a clear enough line, to witness the overseer taking root.
    /// </summary>
    private bool IsExposed(Entity<KsFloodScoutComponent> entity)
    {
        var coordinates = Transform(entity).Coordinates;
        _exposureCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(coordinates, entity.Comp.ExposureSightRange, _exposureCandidates);
        foreach (var (otherUid, _) in _exposureCandidates)
        {
            if (!HasComp<ActorComponent>(otherUid) ||
                HasComp<KsFloodFormComponent>(otherUid) || _mobStateSystem.IsDead(otherUid))
                continue;

            if (_transformSystem.InRange(coordinates, Transform(otherUid).Coordinates, entity.Comp.ExposureRange) ||
                _examineSystem.InRangeUnOccluded(entity.Owner, otherUid, entity.Comp.ExposureSightRange))
                return true;
        }

        return false;
    }
}
