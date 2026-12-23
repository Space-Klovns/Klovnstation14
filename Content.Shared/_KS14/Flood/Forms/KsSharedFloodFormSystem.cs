using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Content.Shared.Buckle;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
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
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private KsFloodLatchSystem _latchSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodHostComponent> _hostQuery = default!;
    [Dependency] private EntityQuery<KsFloodLookComponent> _lookQuery = default!;
    [Dependency] private EntityQuery<KsFloodOverseerComponent> _overseerQuery = default!;
    [Dependency] private EntityQuery<KsFloodSpentComponent> _spentQuery = default!;

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyForms = new();

    [SubscribeLocalEvent]
    private void OnHiveAction(Entity<KsFloodFormComponent> entity, ref KsFloodHiveActionEvent args)
    {
        // The panel is only information, so it needs none of what an ability does.
        if (args.Handled || args.Performer != entity.Owner)
            return;

        args.Handled = _userInterfaceSystem.TryToggleUi(entity.Owner, KsFloodUiKey.Hive, entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnSpentExamined(Entity<KsFloodSpentComponent> entity, ref ExaminedEvent args)
    {
        if (!CanSeeHiveInfo(args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsFloodSpentComponent), KsExaminePriority.State))
            args.PushMarkup(Loc.GetString("ks-flood-spent"));
    }

    /// <summary>
    /// Whether something is alive and not about to be deleted.
    /// </summary>
    public bool IsLiving(EntityUid uid)
        => MobStateSystem.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid);

    /// <summary>
    /// Whether a form is alive and free enough to use any ability.
    /// </summary>
    public bool IsActive(EntityUid uid)
        => IsLiving(uid) && !ContainerSystem.IsEntityOrParentInContainer(uid);

    /// <summary>
    /// Whether something is held in place, by a host it is latched onto or by a seat.
    /// </summary>
    public bool IsHeld(EntityUid uid)
        => _latchSystem.IsLatched(uid) || _buckleSystem.IsBuckled(uid);

    /// <summary>
    /// Whether something is <see cref="IsActive"/> and free to move and interact. What it does by itself bypasses
    /// the action dispatcher, but must obey the same restrictions.
    /// </summary>
    public bool CanAct(EntityUid uid)
        => !TerminatingOrDeleted(uid) && IsActive(uid) && !IsHeld(uid) &&
           _actionBlockerSystem.CanInteract(uid, null);

    /// <summary>
    /// Whether someone may know what only the hive does, such as countdowns: the Flood and ghosts do.
    /// </summary>
    public bool CanSeeHiveInfo(EntityUid viewerUid)
        => _formQuery.HasComp(viewerUid) || _ghostQuery.HasComp(viewerUid);

    /// <summary>
    /// Finds where a form's abilities take effect, or tells its player why it cannot use any.
    /// </summary>
    public bool TryUseAbility(Entity<KsFloodFormComponent?> entity, out EntityUid originUid)
    {
        originUid = entity.Owner;
        if (!IsActive(entity.Owner))
        {
            // Only confinement is worth telling a player who is still alive.
            if (IsLiving(entity.Owner))
                Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-confined"));

            return false;
        }

        if (TryGetAbilityOrigin(entity, out originUid))
            return true;

        Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-view"));
        return false;
    }

    /// <summary>
    /// Tells a form's player why nothing happened. Shared checks predict this; the hive's own only run on the server.
    /// </summary>
    public void Refuse(EntityUid uid, KsPopupMessage reason)
    {
        // An overseer looking through its view does not see its body.
        var sourceUid = _overseerQuery.TryComp(uid, out var overseerComponent) &&
                        overseerComponent is { Viewing: true, View: { } viewUid } && !TerminatingOrDeleted(viewUid)
            ? viewUid
            : uid;
        _popupSystem.PopupEntity(reason, sourceUid, uid);
    }

    /// <summary>
    /// Finds where a form's abilities take effect: at the body, or at the view of an overseer who is using one.
    /// </summary>
    /// <returns>False if the overseer or the view has lost its carpet, and the abilities with it.</returns>
    private bool TryGetAbilityOrigin(Entity<KsFloodFormComponent?> entity, out EntityUid originUid)
    {
        originUid = entity.Owner;
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        if (!_overseerQuery.TryComp(entity.Owner, out var overseerComponent) ||
            overseerComponent is not { Viewing: true, View: { } viewUid })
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
    /// Gets the dead forms in reach that can rise again. Only the server knows whether the hive has room for one.
    /// </summary>
    public void GetFallenFormsInReach(EntityUid uid, float range, List<Entity<KsFloodFormComponent>> fallenForms)
    {
        fallenForms.Clear();
        _nearbyForms.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(uid).Coordinates, range, _nearbyForms);
        foreach (var corpse in _nearbyForms)
        {
            if (corpse.Comp.RevivesAs != null && MobStateSystem.IsDead(corpse) &&
                !EntityManager.IsQueuedForDeletion(corpse) && !_hostQuery.HasComp(corpse) && !IsSpent(corpse) &&
                !ContainerSystem.IsEntityOrParentInContainer(corpse) &&
                _interactionSystem.InRangeUnobstructed(uid, corpse.Owner, range))
                fallenForms.Add(corpse);
        }
    }

    /// <summary>
    /// Sets whether a body has used up its one reanimation.
    /// </summary>
    public void SetReanimated(Entity<KsFloodFormComponent> entity, bool reanimated)
    {
        if (reanimated)
            EnsureComp<KsFloodSpentComponent>(entity);
        else
            RemComp<KsFloodSpentComponent>(entity);
    }

    /// <summary>
    /// Whether a body has used up its one reanimation. A client only knows if <see cref="CanSeeHiveInfo"/>.
    /// </summary>
    public bool IsSpent(EntityUid uid)
        => _spentQuery.HasComp(uid);

    /// <summary>
    /// Sets <see cref="KsFloodFormComponent.HostBonus"/>.
    /// </summary>
    public void SetHostBonus(Entity<KsFloodFormComponent> entity, bool hostBonus)
        => entity.Comp.HostBonus = hostBonus;

    /// <summary>
    /// Gives a form the look of the body it was made from. Does nothing to forms that all look the same.
    /// </summary>
    public void SetLook(Entity<KsFloodLookComponent?> entity, KsFloodLook look)
    {
        if (!_lookQuery.Resolve(ref entity, logMissing: false))
            return;

        entity.Comp!.Look = look;
        Dirty(entity);
    }

    /// <summary>
    /// Gives a form the look of another.
    /// </summary>
    public void CopyLook(EntityUid sourceUid, EntityUid targetUid)
    {
        if (_lookQuery.TryComp(sourceUid, out var sourceComponent))
            SetLook(targetUid, sourceComponent.Look);
    }
}
