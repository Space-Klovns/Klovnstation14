using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.PopupLocalization;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Handles the actions that turn a form into another, or produce one. SharedActionsSystem checks ownership, action
/// blockers and cooldowns, then replays the same event on prediction. Only accepted actions consume a delay.
/// </summary>
public abstract partial class KsSharedFloodEvolutionSystem : EntitySystem
{
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private EntityQuery<KsFloodBasicFormComponent> _basicFormQuery = default!;

    [SubscribeLocalEvent]
    private void OnEvolve(Entity<KsFloodFormComponent> entity, ref KsFloodEvolveActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !args.Forms.Contains(entity.Comp.Form) ||
            !_formSystem.TryUseAbility(entity.AsNullable(), out _))
            return;

        if (GetEvolveRefusal(entity, args) is { } reason)
        {
            _formSystem.Refuse(entity, reason);
            return;
        }

        args.Handled = true;
        Evolve(entity, args);
    }

    [SubscribeLocalEvent]
    private void OnSpawn(Entity<KsFloodFormComponent> entity, ref KsFloodSpawnActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !args.Forms.Contains(entity.Comp.Form) ||
            !_formSystem.TryUseAbility(entity.AsNullable(), out var originUid))
            return;

        if (GetSpawnRefusal(args) is { } reason)
        {
            _formSystem.Refuse(entity, reason);
            return;
        }

        args.Handled = true;
        Spawn(originUid, args);
    }

    /// <summary>
    /// Why a form cannot evolve now, or null if it can. The server adds the checks that need the whole hive.
    /// </summary>
    protected virtual KsPopupMessage? GetEvolveRefusal(Entity<KsFloodFormComponent> entity, KsFloodEvolveActionEvent args)
    {
        // No direct promotion of admin variants or repeat evolution to heal.
        if (args.NeedsBasicForm && !_basicFormQuery.HasComp(entity))
            return KsPopupMessage.Create("ks-flood-refused-evolved");

        if (args.NeedsLeadership && entity.Comp.Silenced)
            return KsPopupMessage.Create("ks-flood-reserved");

        if (args.NeedsCarpet && !_carpetSystem.IsOnCarpet(entity))
            return KsPopupMessage.Create("ks-flood-refused-carpet");

        return null;
    }

    /// <summary>
    /// Why a form cannot be produced now, or null if it can. Only the server knows how full the hive is.
    /// </summary>
    protected virtual KsPopupMessage? GetSpawnRefusal(KsFloodSpawnActionEvent args) => null;

    /// <summary>
    /// Replaces the body. The client only predicts the cooldown: it must never replace a player or their mind.
    /// </summary>
    protected virtual void Evolve(EntityUid uid, KsFloodEvolveActionEvent args) { }

    /// <summary>
    /// Produces a form at the origin. The client only predicts the cooldown.
    /// </summary>
    protected virtual void Spawn(EntityUid originUid, KsFloodSpawnActionEvent args) { }
}
