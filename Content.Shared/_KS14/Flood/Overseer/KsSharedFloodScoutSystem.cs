using Content.Shared.Actions;
using Content.Shared.Interaction.Events;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Handles what a scout can do: nothing but choose where to become the overseer.
/// </summary>
public abstract partial class KsSharedFloodScoutSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actionsSystem = default!;

    [SubscribeLocalEvent]
    private void OnScoutInteract(Entity<KsFloodScoutComponent> entity, ref InteractionAttemptEvent args)
        => args.Cancelled = true;

    [SubscribeLocalEvent]
    private void OnPlaceAction(Entity<KsFloodScoutComponent> entity, ref KsFloodPlaceActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || EntityManager.IsQueuedForDeletion(entity.Owner))
            return;

        args.Handled = PlaceOverseer(entity);

        // Only a handled action is delayed, and judging a site is costly even when it is refused.
        if (!args.Handled && args.Action.Comp != null)
            _actionsSystem.StartUseDelay(args.Action.AsNullable());
    }

    /// <summary>
    /// Crew outside the client's PVS still count, so only the server can approve a site.
    /// </summary>
    protected virtual bool PlaceOverseer(Entity<KsFloodScoutComponent> entity) => false;
}
