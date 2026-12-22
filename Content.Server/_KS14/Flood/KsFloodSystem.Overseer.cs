using Content.Server.NPC;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Physics;
using Content.Shared.Station.Components;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private SharedEyeSystem _eyes = default!;
    private static readonly EntProtoId Viewpoint = "KsFloodView";
    private static readonly EntProtoId RallyMarker = "KsFloodRallyMarker";
    private static readonly EntProtoId AttackMarker = "KsFloodAttackMarker";

    private bool ToggleView(EntityUid uid)
    {
        var form = Comp<KsFloodFormComponent>(uid);
        if (form.View != null)
        {
            EndView(uid, form);
            return true;
        }

        if (!HasComp<ActorComponent>(uid) || !HasComp<EyeComponent>(uid))
            return false;

        var view = SpawnAtPosition(Viewpoint, Transform(uid).Coordinates);
        form.View = view;
        Dirty(uid, form);
        _eyes.SetTarget(uid, view);
        Movers.SetRelay(uid, view);
        return true;
    }

    private void EndView(EntityUid uid, KsFloodFormComponent form, bool dirty = true)
    {
        if (form.View is not { } view)
            return;

        form.View = null;
        if (!TerminatingOrDeleted(uid))
        {
            if (TryComp<EyeComponent>(uid, out var eye) && eye.Target == view)
                _eyes.SetTarget(uid, null, eye);
            if (TryComp<RelayInputMoverComponent>(uid, out var relay) && relay.RelayEntity == view)
                RemComp<RelayInputMoverComponent>(uid);
            if (dirty)
                Dirty(uid, form);
        }

        if (!TerminatingOrDeleted(view))
            QueueDel(view);
    }

    [SubscribeLocalEvent]
    private void OnDetached(Entity<KsFloodFormComponent> ent, ref PlayerDetachedEvent args)
        => EndView(ent.Owner, ent.Comp);

    [SubscribeLocalEvent]
    private void OnFormShutdown(Entity<KsFloodFormComponent> ent, ref ComponentShutdown args)
    {
        // Removing the form (as well as deleting its entity) must release
        // the host and camera. The buckle system owns terminating transforms.
        EndView(ent.Owner, ent.Comp, dirty: false);
        if (ent.Comp.Host is not { } host)
            return;

        if (TerminatingOrDeleted(ent.Owner))
            ClearHost(host, ent.Owner);
        else
            Detach(ent);
    }

    private void UpdateScouts(TimeSpan now)
    {
        var views = EntityQueryEnumerator<KsFloodViewComponent>();
        while (views.MoveNext(out var uid, out var view))
        {
            if (!view.Scouting)
                continue;

            if (HasComp<ActorComponent>(uid))
                view.AbandonAt = null;
            else if ((view.AbandonAt ??= now + TimeSpan.FromMinutes(1)) <= now)
                QueueDel(uid);
        }
    }

    protected override bool PlaceOverseer(EntityUid uid)
    {
        if (!HasComp<ActorComponent>(uid) || !_mind.TryGetMind(uid, out var id, out var mind))
            return false;

        if (!_leadershipSystem.CanLead(uid))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-reserved"), uid, uid);
            return false;
        }

        var xform = Transform(uid);
        if (xform.GridUid is not { } grid || !HasComp<StationMemberComponent>(grid) ||
            !TryComp<MapGridComponent>(grid, out var map) ||
            !MapSystem.TryGetTileRef(grid, map, xform.Coordinates, out var tile) ||
            tile.Tile.IsEmpty || _turf.IsSpace(tile) || _turf.IsTileBlocked(tile, CollisionGroup.MobMask))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        foreach (var other in _lookup.GetEntitiesInRange(xform.Coordinates, 13f))
        {
            if (!HasComp<ActorComponent>(other) || !HasComp<MobStateComponent>(other) ||
                HasComp<KsFloodFormComponent>(other) || State.IsDead(other))
                continue;

            if (Transforms.InRange(xform.Coordinates, Transform(other).Coordinates, 7f) ||
                _interaction.InRangeUnobstructed(uid, other, 13f))
            {
                _popup.PopupEntity(KsPopupMessage.Create("ks-flood-exposed"), uid, uid);
                return false;
            }
        }

        if (!CarpetSystem.IsOnCarpet(uid) && !_buildingSystem.TryBuild(uid, KsSharedFloodCarpetSystem.CarpetPrototype))
        {
            _popup.PopupEntity(KsPopupMessage.Create("ks-flood-blocked"), uid, uid);
            return false;
        }

        var body = SpawnAtPosition(Overseer, MapSystem.GridTileToLocal(grid, map, tile.GridIndices));
        _mind.TransferTo(id, body, mind: mind);
        QueueDel(uid);
        return true;
    }

    protected override void OrderTile(EntityUid origin, EntityCoordinates target)
    {
        EntityUid? enemy = null;
        foreach (var candidate in _lookup.GetEntitiesInRange(target, 0.6f))
        {
            if (HasComp<HumanoidProfileComponent>(candidate) && !HasComp<KsFloodFormComponent>(candidate) &&
                State.IsAlive(candidate) && !Containers.IsEntityOrParentInContainer(candidate) &&
                Transforms.InRange(target, Transform(candidate).Coordinates, 0.75f))
            {
                enemy = candidate;
                break;
            }
        }

        IssueOrder(origin, target, enemy);
    }

    private void IssueOrder(EntityUid origin, EntityCoordinates target, EntityUid? enemy)
    {
        var directed = false;
        foreach (var ally in _lookup.GetEntitiesInRange(Transform(origin).Coordinates, 35f))
        {
            if (!HasComp<KsFloodFormComponent>(ally) || !State.IsAlive(ally) || !IsAutonomous(ally) ||
                Buckle.IsBuckled(ally) || !_npc.TryGetNpc(ally, out var npc))
                continue;

            if (enemy is { } victim)
            {
                npc.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
                _npc.SetBlackboard(ally, NPCBlackboard.CurrentOrderedTarget, victim);
            }
            else
            {
                npc.Blackboard.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
                _npc.SetBlackboard(ally, NPCBlackboard.FollowTarget, target);
            }

            ClearCoordination(ally, npc.Blackboard);
            _sensors.RequestReplan(ally);
            directed = true;
        }

        if (directed)
            SpawnAtPosition(enemy == null ? RallyMarker : AttackMarker, target);
    }
}
