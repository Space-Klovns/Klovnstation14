using Content.Shared._KS14.Flood.Biomass;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Handles the actions that turn a form into another, or produce one. SharedActionsSystem checks ownership, action
/// blockers and cooldowns, then replays the same event on prediction. Only accepted actions consume a delay.
/// </summary>
public abstract partial class KsSharedFloodEvolutionSystem : EntitySystem
{
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;

    [SubscribeLocalEvent]
    private void OnEvolve(Entity<KsFloodFormComponent> entity, ref KsFloodEvolveActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.IsActive(entity) ||
            !_formSystem.TryGetAbilityOrigin(entity.AsNullable(), out _) ||
            !args.Forms.Contains(entity.Comp.Form) ||
            args.NeedsLeadership && entity.Comp.Silenced ||
            args.NeedsCarpet && !_carpetSystem.IsOnCarpet(entity))
            return;

        args.Handled = TryEvolve(entity, args);
    }

    [SubscribeLocalEvent]
    private void OnSpawn(Entity<KsFloodFormComponent> entity, ref KsFloodSpawnActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.IsActive(entity) ||
            !_formSystem.TryGetAbilityOrigin(entity.AsNullable(), out var originUid) ||
            !args.Forms.Contains(entity.Comp.Form))
            return;

        args.Handled = TrySpawn(originUid, args);
    }

    /// <summary>
    /// Makes the checks that need the whole hive, and replaces the body if they pass.
    /// </summary>
    protected abstract bool TryEvolve(EntityUid uid, KsFloodEvolveActionEvent args);

    /// <summary>
    /// Produces a form if the hive has room for it.
    /// </summary>
    protected abstract bool TrySpawn(EntityUid originUid, KsFloodSpawnActionEvent args);
}
