using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Chain;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.ActionBlocker;
using Content.Shared.Body.Components;
using Content.Shared.DragDrop;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;

namespace Content.Shared._KS14.Plumbing.IvPump;

public abstract partial class KsSharedPlumbingIvPumpSystem : EntitySystem
{
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;

    [Dependency] protected EntityQuery<BloodstreamComponent> BloodstreamQuery = default!;

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsPlumbingIvPumpComponent> entity, ref ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsPlumbingIvPumpComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString("ks-plumbing-ivpump-examined", ("mode", entity.Comp.Mode.ToString())));
        }
    }

    protected void UpdateState(Entity<KsPlumbingIvPumpComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp))
            return;

        var active = entity.Comp.ChainStartUid is { };
        if (TryComp<PlumbingOutletComponent>(entity.Owner, out var outletComponent))
        {
            outletComponent.Enabled = active;
            Dirty(entity.Owner, outletComponent);
        }

        if (TryComp<AppearanceComponent>(entity.Owner, out var appearanceComponent))
        {
            _appearanceSystem.SetData(entity.Owner, KsPlumbingIvPumpVisuals.Active, active, component: appearanceComponent);
            _appearanceSystem.SetData(entity.Owner, KsPlumbingIvPumpVisuals.Injecting, entity.Comp.Mode == KsPlumbingIvPumpMode.Injecting, component: appearanceComponent);
        }
    }

    private void SetMode(Entity<KsPlumbingIvPumpComponent> entity, KsPlumbingIvPumpMode newMode)
    {
        if (entity.Comp.Mode == newMode)
            return;

        switch (newMode)
        {
            case KsPlumbingIvPumpMode.Injecting:
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-plumbing-ivpump-setto-injecting"), entity.Owner, type: PopupType.Small);
                break;
            case KsPlumbingIvPumpMode.Drawing:
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-plumbing-ivpump-setto-drawing"), entity.Owner, type: PopupType.Small);
                break;
            default:
                throw new InvalidOperationException("Invalid mode for IV pump: " + newMode.ToString());
        }

        entity.Comp.Mode = newMode;
        Dirty(entity);
        UpdateState(entity!);
    }

    [SubscribeLocalEvent]
    private void OnCanDrag(Entity<KsPlumbingIvPumpComponent> entity, ref CanDragEvent args)
    {
        args.Handled = true;
    }

    [SubscribeLocalEvent]
    private void OnCanDropDragged(Entity<KsPlumbingIvPumpComponent> entity, ref CanDropDraggedEvent args)
    {
        args.Handled = true;
        if (args.CanDrop)
            return;

        args.CanDrop = CanLink(args.User, args.Target);
    }

    /// <summary>
    ///     Whether the user can hook the target up to an IV pump: it needs blood, and not to be hooked up already.
    /// </summary>
    protected bool CanLink(EntityUid userUid, EntityUid targetUid)
    {
        return !HasComp<ChainEdgeComponent>(targetUid) &&
            BloodstreamQuery.HasComponent(targetUid) &&
            _actionBlockerSystem.CanComplexInteract(userUid);
    }

    [SubscribeLocalEvent]
    private void OnActivateInWorld(Entity<KsPlumbingIvPumpComponent> entity, ref ActivateInWorldEvent args)
    {
        if (!args.Complex ||
            args.Handled)
            return;

        switch (entity.Comp.Mode)
        {
            case KsPlumbingIvPumpMode.Injecting:
                SetMode(entity, KsPlumbingIvPumpMode.Drawing);
                break;
            case KsPlumbingIvPumpMode.Drawing:
                SetMode(entity, KsPlumbingIvPumpMode.Injecting);
                break;
            default:
                return;
        }

        args.Handled = true;
    }
}
