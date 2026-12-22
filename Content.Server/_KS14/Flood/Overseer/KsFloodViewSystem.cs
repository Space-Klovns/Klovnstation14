using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodViewSystem : KsSharedFloodViewSystem
{
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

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
    private void OnMobStateChanged(Entity<KsFloodOverseerComponent> entity, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            EndView(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodOverseerComponent> entity, ref ComponentShutdown args)
    {
        // Removing the component, and not only its entity, must release the camera.
        EndView(entity, dirty: false);
    }
}
