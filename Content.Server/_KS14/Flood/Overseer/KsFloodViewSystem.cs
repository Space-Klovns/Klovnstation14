using System.Collections.Generic;
using Content.Server._KS14.Flood.Biomass;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Biomass;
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
using Robust.Shared.Containers;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodViewSystem : KsSharedFloodViewSystem
{
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    private readonly HashSet<Entity<MobStateComponent>> _exposureCandidates = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var viewQuery = EntityQueryEnumerator<KsFloodViewComponent>();
        while (viewQuery.MoveNext(out var uid, out var viewComponent))
        {
            if (!viewComponent.Scouting)
                continue;

            if (HasComp<ActorComponent>(uid))
                viewComponent.AbandonAt = null;
            else if ((viewComponent.AbandonAt ??= _gameTiming.CurTime + viewComponent.AbandonDelay) <= _gameTiming.CurTime)
                QueueDel(uid);
        }

        var overseerQuery = EntityQueryEnumerator<KsFloodOverseerComponent>();
        while (overseerQuery.MoveNext(out var uid, out var overseerComponent))
        {
            if (overseerComponent.View is not { } viewUid || EntityManager.IsQueuedForDeletion(uid) ||
                !_mobStateSystem.IsAlive(uid))
                continue;

            if (TerminatingOrDeleted(viewUid) || !CarpetSystem.IsOnCarpet(viewUid) || !CarpetSystem.IsOnCarpet(uid) ||
                _containerSystem.IsEntityOrParentInContainer(uid))
                EndView((uid, overseerComponent));
        }
    }

    /// <inheritdoc/>
    protected override bool StartView(Entity<KsFloodOverseerComponent> entity)
    {
        if (!HasComp<ActorComponent>(entity) || !HasComp<EyeComponent>(entity))
            return false;

        var viewUid = SpawnAtPosition(entity.Comp.ViewPrototype, Transform(entity).Coordinates);
        entity.Comp.View = viewUid;
        Dirty(entity);
        EyeSystem.SetTarget(entity, viewUid);
        MoverController.SetRelay(entity, viewUid);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnDetached(Entity<KsFloodOverseerComponent> entity, ref PlayerDetachedEvent args)
        => EndView(entity);

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodOverseerComponent> entity, ref ComponentShutdown args)
    {
        // Removing the component, and not only its entity, must release the camera.
        EndView(entity, dirty: false);
    }

    protected override bool PlaceOverseer(Entity<KsFloodViewComponent> entity)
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

        var tile = MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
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

            if (TransformSystem.InRange(transformComponent.Coordinates, Transform(otherUid).Coordinates, entity.Comp.ExposureRange) ||
                _interactionSystem.InRangeUnobstructed(uid, otherUid, entity.Comp.ExposureSightRange))
            {
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-exposed"), uid, uid);
                return false;
            }
        }

        if (!CarpetSystem.IsOnCarpet(uid) && !_buildingSystem.TryBuild(uid, KsSharedFloodCarpetSystem.CarpetPrototype))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        var bodyUid = SpawnAtPosition(entity.Comp.OverseerPrototype, MapSystem.GridTileToLocal(gridUid, gridComponent, tile));
        _mindSystem.TransferTo(mindUid, bodyUid, mind: mindComponent);
        QueueDel(uid);
        return true;
    }
}
