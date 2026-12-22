using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Flood.Tiles;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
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
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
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
                scoutComponent.AbandonAt = null;
            else if ((scoutComponent.AbandonAt ??= _gameTiming.CurTime + scoutComponent.AbandonDelay) <= _gameTiming.CurTime)
                QueueDel(uid);
        }
    }

    protected override bool PlaceOverseer(Entity<KsFloodScoutComponent> entity)
    {
        var uid = entity.Owner;
        if (!HasComp<ActorComponent>(uid) || !_mindSystem.TryGetMind(uid, out var mindUid, out var mindComponent))
            return false;

        if (!_leadershipSystem.CanLead(uid))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-reserved"), uid, uid);
            return false;
        }

        var transformComponent = Transform(uid);
        if (transformComponent.GridUid is not { } gridUid || !HasComp<StationMemberComponent>(gridUid) ||
            !TryComp<MapGridComponent>(gridUid, out var gridComponent))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        var tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        if (!_tileSystem.IsOpenTile((gridUid, gridComponent), tile, CollisionGroup.MobMask))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        _exposureCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(transformComponent.Coordinates, entity.Comp.ExposureSightRange, _exposureCandidates);
        foreach (var (otherUid, _) in _exposureCandidates)
        {
            if (!HasComp<ActorComponent>(otherUid) ||
                HasComp<KsFloodFormComponent>(otherUid) || _mobStateSystem.IsDead(otherUid))
                continue;

            if (_transformSystem.InRange(transformComponent.Coordinates, Transform(otherUid).Coordinates, entity.Comp.ExposureRange) ||
                _interactionSystem.InRangeUnobstructed(uid, otherUid, entity.Comp.ExposureSightRange))
            {
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-exposed"), uid, uid);
                return false;
            }
        }

        if (!_carpetSystem.IsOnCarpet(uid) && !_buildingSystem.TryBuild(uid, KsSharedFloodCarpetSystem.CarpetPrototype))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        var bodyUid = SpawnAtPosition(entity.Comp.OverseerPrototype, _mapSystem.GridTileToLocal(gridUid, gridComponent, tile));
        _mindSystem.TransferTo(mindUid, bodyUid, mind: mindComponent);
        QueueDel(uid);
        return true;
    }
}
