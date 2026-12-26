using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.SpawnPicker;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mind;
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
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private KsFloodSpawnSiteSystem _spawnSiteSystem = default!;
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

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
                PlaceForThem((uid, scoutComponent));
        }
    }

    // Runs from when a player first has the scout, and leaving and coming back does not restart it.
    private void UpdatePlacementDeadline(Entity<KsFloodScoutComponent> entity)
    {
        var deadline = entity.Comp.PlaceBy ??= _gameTiming.CurTime + entity.Comp.PlaceTime;
        var remaining = deadline - _gameTiming.CurTime;
        if (remaining <= TimeSpan.Zero)
        {
            PlaceForThem(entity);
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

    /// <summary>
    /// Time is up, or the scout was left without a player, so the overseer takes root where the picker says. A mind the
    /// scout still has goes with it; otherwise a ghost can take it over. The scout is deleted if the hive can no longer
    /// take a leader or there is no station, and tries again later if no place will do, in time settling for any open floor.
    /// </summary>
    private void PlaceForThem(Entity<KsFloodScoutComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextPlaceAttempt)
            return;

        if (!_leadershipSystem.CanLead(entity.Owner) || _spawnSiteSystem.GetStationGrid(entity) is not { } grid)
        {
            QueueDel(entity);
            return;
        }

        var siteRole = GetSiteRole(entity.Comp);
        entity.Comp.NextPlaceAttempt = _gameTiming.CurTime + siteRole.RetryInterval;
        var lastResort = entity.Comp.FailedPlaceAttempts >= entity.Comp.LastResortAfter;
        if (!_spawnSiteSystem.TryPick(grid, siteRole.Site, out var pick, lastResort: lastResort))
        {
            entity.Comp.FailedPlaceAttempts++;
            return;
        }

        Entity<MindComponent>? mind = _mindSystem.TryGetMind(entity, out var mindUid, out var mindComponent)
            ? (mindUid, mindComponent)
            : null;
        _transformSystem.SetCoordinates(entity, pick.Coordinates);
        if (TryTakeRoot(entity, mind, grid, _mapSystem.TileIndicesFor(grid, grid, pick.Coordinates)) is { } bodyUid)
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-placed-for-you"), bodyUid, bodyUid, PopupType.Large);
    }

    protected override bool PlaceOverseer(Entity<KsFloodScoutComponent> entity)
    {
        var uid = entity.Owner;
        if (!HasComp<ActorComponent>(uid) || !_mindSystem.TryGetMind(uid, out var mindUid, out var mindComponent))
            return false;

        if (GetPlaceRefusal(entity, out var grid, out var tile) is { } reason)
        {
            _formSystem.Refuse(uid, reason);
            return false;
        }

        if (TryTakeRoot(entity, (mindUid, mindComponent), grid, tile) != null)
            return true;

        _formSystem.Refuse(uid, KsPopupMessage.Create("ks-flood-blocked"));
        return false;
    }

    // Laying the carpet changes the floor, so it only happens once nothing else stands in the way.
    private EntityUid? TryTakeRoot(
        Entity<KsFloodScoutComponent> entity,
        Entity<MindComponent>? mind,
        Entity<MapGridComponent> grid,
        Vector2i tile)
    {
        var uid = entity.Owner;
        if (!_carpetSystem.IsOnCarpet(uid) && !_buildingSystem.TryBuild(uid, KsSharedFloodCarpetSystem.CarpetPrototype))
            return null;

        var bodyUid = SpawnAtPosition(entity.Comp.OverseerPrototype, _mapSystem.GridTileToLocal(grid, grid, tile));
        if (mind is { } mindEntity)
            _mindSystem.TransferTo(mindEntity, bodyUid, mind: mindEntity.Comp);

        QueueDel(uid);
        return bodyUid;
    }

    private KsFloodScoutRoleComponent GetSiteRole(KsFloodScoutComponent scoutComponent)
    {
        return ProtoMan.Index(scoutComponent.SiteSpawner).TryComp<KsFloodScoutRoleComponent>(out var roleComponent, Factory)
            ? roleComponent
            : new KsFloodScoutRoleComponent();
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

        // The same rules the picker goes by, with the player's own, shorter distances.
        var rules = new KsSpawnRules(entity.Comp.ExposureRange, entity.Comp.ExposureSightRange, AllowSecure: false, AllowBadAir: false);
        return _spawnSiteSystem.Check(grid, tile, GetSiteRole(entity.Comp).Site, rules) switch
        {
            null => null,
            KsSpawnRefusal.Secure => KsPopupMessage.Create("ks-flood-secure"),
            KsSpawnRefusal.Crew => KsPopupMessage.Create("ks-flood-exposed"),
            KsSpawnRefusal.BadAir => KsPopupMessage.Create("ks-flood-bad-air"),
            _ => KsPopupMessage.Create("ks-flood-blocked"),
        };
    }
}
