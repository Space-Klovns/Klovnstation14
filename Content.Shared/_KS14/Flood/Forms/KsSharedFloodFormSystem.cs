using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Flood.Forms;

/// <summary>
/// Owns <see cref="KsFloodFormComponent"/>, and decides whether and where a form can use its abilities.
/// </summary>
public abstract partial class KsSharedFloodFormSystem : EntitySystem
{
    [Dependency] protected KsSharedFloodCarpetSystem CarpetSystem = default!;
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] protected SharedContainerSystem ContainerSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;
    [Dependency] private EntityQuery<KsFloodOverseerComponent> _overseerQuery = default!;

    [SubscribeLocalEvent]
    private void OnHiveAction(Entity<KsFloodFormComponent> entity, ref KsFloodHiveActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !IsActive(entity) ||
            !TryGetAbilityOrigin(entity.AsNullable(), out _))
            return;

        args.Handled = _userInterfaceSystem.TryToggleUi(entity.Owner, KsFloodUiKey.Hive, entity.Owner);
    }

    /// <summary>
    /// Whether a form is alive and free enough to use any ability.
    /// </summary>
    public bool IsActive(EntityUid uid)
        => MobStateSystem.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           !ContainerSystem.IsEntityOrParentInContainer(uid);

    /// <summary>
    /// Finds where a form's abilities take effect: at the body, or at the view of an overseer who is using one.
    /// </summary>
    /// <returns>False if the overseer or the view has lost its carpet, and the abilities with it.</returns>
    public bool TryGetAbilityOrigin(Entity<KsFloodFormComponent?> entity, out EntityUid originUid)
    {
        originUid = entity.Owner;
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        if (!_overseerQuery.TryComp(entity.Owner, out var overseerComponent) || overseerComponent.View is not { } viewUid)
            return true;

        originUid = viewUid;
        return !TerminatingOrDeleted(viewUid) && CarpetSystem.IsOnCarpet(entity.Owner) &&
               CarpetSystem.IsOnCarpet(viewUid);
    }

    /// <summary>
    /// Cuts a form off from the chorus, or restores it.
    /// </summary>
    public void SetSilenced(Entity<KsFloodFormComponent> entity, bool silenced)
    {
        entity.Comp.Silenced = silenced;
        Dirty(entity);
    }

    /// <summary>
    /// Sets whether a body has used up its one reanimation.
    /// </summary>
    public void SetReanimated(Entity<KsFloodFormComponent> entity, bool reanimated)
        => entity.Comp.Reanimated = reanimated;

    public void SetHostBonus(Entity<KsFloodFormComponent> entity, bool hostBonus)
        => entity.Comp.HostBonus = hostBonus;
}
