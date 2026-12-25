using System.Numerics;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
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
            if (!overseerComponent.Viewing || EntityManager.IsQueuedForDeletion(uid) ||
                !_mobStateSystem.IsAlive(uid))
                continue;

            if (overseerComponent.View is not { } viewUid || TerminatingOrDeleted(viewUid) ||
                !CarpetSystem.IsOnCarpet(viewUid) || !CarpetSystem.IsOnCarpet(uid) ||
                _containerSystem.IsEntityOrParentInContainer(uid))
                EndView((uid, overseerComponent));
        }
    }

    // Kept from the start, so that the client has it to move to before the server answers.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodOverseerComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.View = SpawnAttachedTo(entity.Comp.ViewPrototype, new EntityCoordinates(entity, Vector2.Zero));
        Dirty(entity);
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
        EndView(entity);
        if (!TerminatingOrDeleted(entity.Comp.View))
            QueueDel(entity.Comp.View);
    }
}
