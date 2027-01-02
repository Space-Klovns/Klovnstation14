using Content.Shared._KS14.Weapons.Hitscan;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.Weapons.AimedApart;

/// <summary>
/// Has shots hit only the one they are meant for, of a <see cref="KsAimedApartFromMountComponent"/> rider and its mount.
/// </summary>
public sealed partial class KsAimedApartFromMountSystem : EntitySystem
{
    [Dependency] private StandingStateSystem _standingStateSystem = default!;
    [Dependency] private EntityQuery<KsAimedApartFromMountComponent> _riderQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ProjectileComponent> _projectileQuery = default!;
    [Dependency] private EntityQuery<TargetedProjectileComponent> _targetedQuery = default!;

    [SubscribeLocalEvent]
    private void OnModifyHitscanTargets(ref KsModifyHitscanTargetsEvent args)
    {
        var targetUid = args.Target;
        args.Results.RemoveAll(hit => IsMountOf(hit.HitEntity, targetUid) || IsHiddenByMount(hit.HitEntity, targetUid));
    }

    [SubscribeLocalEvent]
    private void OnRiderPreventCollide(Entity<KsAimedApartFromMountComponent> entity, ref PreventCollideEvent args)
    {
        if (!args.Cancelled && _projectileQuery.HasComp(args.OtherEntity) &&
            IsHiddenByMount(entity, _targetedQuery.CompOrNull(args.OtherEntity)?.Target))
            args.Cancelled = true;
    }

    // On the shot, as nothing marks a mount.
    [SubscribeLocalEvent]
    private void OnShotPreventCollide(Entity<TargetedProjectileComponent> entity, ref PreventCollideEvent args)
    {
        if (!args.Cancelled && _projectileQuery.HasComp(entity) && IsMountOf(args.OtherEntity, entity.Comp.Target))
            args.Cancelled = true;
    }

    private bool IsMountOf(EntityUid uid, EntityUid? targetUid)
        => targetUid is { } riderUid && TryGetMount(riderUid, out var mountUid) && mountUid == uid;

    // TODO: judge the mount's standing as a lagging shooter saw it, as RequireProjectileTargetSystem.KsRequiresTarget does
    //  for what is lying down. This reads the current state, for hitscan and projectiles alike, so around the moment a mount
    //  goes down or gets up its rider can be hit or passed through against what the shooter saw.
    private bool IsHiddenByMount(EntityUid uid, EntityUid? targetUid)
        => uid != targetUid && TryGetMount(uid, out var mountUid) && !_standingStateSystem.IsDown(mountUid);

    private bool TryGetMount(EntityUid riderUid, out EntityUid mountUid)
    {
        mountUid = default;
        // A target may be deleted while the shot is on its way.
        if (!_riderQuery.HasComp(riderUid) || !EntityManager.TransformQuery.TryComp(riderUid, out var transformComponent))
            return false;

        mountUid = transformComponent.ParentUid;
        return _mobStateQuery.HasComp(mountUid);
    }
}
