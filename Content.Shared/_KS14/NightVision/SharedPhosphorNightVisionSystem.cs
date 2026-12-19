using Content.Shared.Actions;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Switches night vision sources (<see cref="PhosphorNightVisionComponent"/>) on and off, gives out their toggle
///         actions, and asks the client to refresh its viewer's night vision whenever a source changes.
/// </summary>
public abstract partial class SharedPhosphorNightVisionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private EntityQuery<PhosphorNightVisionComponent> _nightVisionQuery = default!;

    [SubscribeLocalEvent]
    private void OnGlowStartup(Entity<PhosphorNightVisionGlowComponent> entity, ref ComponentStartup args)
    {
        entity.Comp.StartTime = _gameTiming.CurTime;
        Dirty(entity);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<PhosphorNightVisionComponent> entity, ref ComponentStartup args)
    {
        if (entity.Comp.RelayOverlay)
            return;

        RefreshOverlay(entity, activeNightVision: entity);
        _actionsSystem.AddAction(entity, ref entity.Comp.ActionEntity, entity.Comp.Action);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<PhosphorNightVisionComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.RelayOverlay)
            return;

        RefreshOverlay(entity, activeNightVision: entity);
        _actionsSystem.RemoveAction(entity.Owner, entity.Comp.ActionEntity);
    }

    [SubscribeLocalEvent]
    private void OnGotEquipped(Entity<PhosphorNightVisionComponent> entity, ref GotEquippedEvent args)
    {
        if (!entity.Comp.RelayOverlay)
            return;

        RefreshOverlay(args.EquipTarget, activeNightVision: entity);

        if (_gameTiming.IsFirstTimePredicted)
            _actionsSystem.AddAction(args.EquipTarget, ref entity.Comp.ActionEntity, entity.Comp.Action, entity);
    }

    [SubscribeLocalEvent]
    private void OnGotUnequipped(Entity<PhosphorNightVisionComponent> entity, ref GotUnequippedEvent args)
    {
        if (!entity.Comp.RelayOverlay)
            return;

        // Taken off, they switch off; on every predicted pass, so that a re-predicted tick agrees with the first. Not
        //      while a state is applied: the server's state already says so.
        if (entity.Comp.Enabled && !_gameTiming.ApplyingState)
        {
            entity.Comp.Enabled = false;
            Dirty(entity);
        }

        RefreshOverlay(args.EquipTarget, activeNightVision: entity);
    }

    [SubscribeLocalEvent]
    private void OnRefreshWorn(Entity<PhosphorNightVisionComponent> entity, ref InventoryRelayedEvent<RefreshPhosphorNightVisionEvent> args)
    {
        AddIfEnabled(entity, ref args.Args);
    }

    [SubscribeLocalEvent]
    private void OnRefresh(Entity<PhosphorNightVisionComponent> entity, ref RefreshPhosphorNightVisionEvent args)
    {
        AddIfEnabled(entity, ref args);
    }

    private static void AddIfEnabled(Entity<PhosphorNightVisionComponent> entity, ref RefreshPhosphorNightVisionEvent args)
    {
        if (entity.Comp.Enabled)
            args.Entities.Add(entity);
    }

    /// <remarks>
    ///     Toggles on every predicted pass, not just the first: a state reset puts the server's value back until the
    ///         server has the toggle too, and the re-predicted ticks have to switch it again or the client's night vision
    ///         goes off and back on.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnToggleAction(TogglePhosphorNightVisionEvent args)
    {
        var nightVisionUid = args.Action.Comp.Container;
        if (!_nightVisionQuery.TryComp(nightVisionUid, out var nightVisionComponent))
            return;

        SetEnabled((nightVisionUid.Value, nightVisionComponent), !nightVisionComponent.Enabled, args.Performer);
        args.Handled = true;
    }

    /// <summary>
    ///     Switches a night vision source on or off.
    /// </summary>
    /// <param name="entity">The night vision source.</param>
    /// <param name="enabled">Whether to switch it on.</param>
    /// <param name="viewerUid">Who sees through it, whose night vision is refreshed; the source itself if null.</param>
    public void SetEnabled(Entity<PhosphorNightVisionComponent?> entity, bool enabled, EntityUid? viewerUid = null)
    {
        if (!_nightVisionQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        if (entity.Comp.Enabled == enabled)
            return;

        entity.Comp.Enabled = enabled;
        Dirty(entity.Owner, entity.Comp);

        RefreshOverlay(viewerUid ?? entity.Owner, activeNightVision: (entity.Owner, entity.Comp));
    }

    /// <summary>
    ///     Brings the night vision <paramref name="viewerUid"/> sees through up to date with its sources. Does
    ///         anything only on the client, for its own viewer, and only once the frame's prediction has run.
    /// </summary>
    /// <param name="viewerUid">Who sees through the night vision.</param>
    /// <param name="activeNightVision">The source that just changed, if one did.</param>
    public virtual void RefreshOverlay(EntityUid viewerUid, Entity<PhosphorNightVisionComponent>? activeNightVision = null) { }
}

/// <summary>
///     Collects the night vision sources that are switched on for a viewer: on the viewer itself, or worn by them.
/// </summary>
[ByRefEvent]
public record struct RefreshPhosphorNightVisionEvent() : IInventoryRelayEvent
{
    public SlotFlags TargetSlots => SlotFlags.WITHOUT_POCKET;

    public HashSet<Entity<PhosphorNightVisionComponent>> Entities = new();
}
