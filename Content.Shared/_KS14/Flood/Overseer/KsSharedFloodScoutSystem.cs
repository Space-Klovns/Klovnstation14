using Content.Shared.Interaction.Events;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Handles what a scout can do: nothing but choose where to become the overseer.
/// </summary>
public abstract partial class KsSharedFloodScoutSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnScoutInteract(Entity<KsFloodScoutComponent> entity, ref InteractionAttemptEvent args)
        => args.Cancelled = true;

    [SubscribeLocalEvent]
    private void OnPlaceAction(Entity<KsFloodScoutComponent> entity, ref KsFloodPlaceActionEvent args)
    {
        if (!args.Handled && args.Performer == entity.Owner && !EntityManager.IsQueuedForDeletion(entity.Owner))
            args.Handled = PlaceOverseer(entity);
    }

    /// <summary>
    /// Crew outside the client's PVS still count, so only the server can approve a site.
    /// </summary>
    protected virtual bool PlaceOverseer(Entity<KsFloodScoutComponent> entity) => false;
}
