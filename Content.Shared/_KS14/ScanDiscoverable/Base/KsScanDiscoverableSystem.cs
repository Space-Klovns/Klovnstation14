using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Player;

namespace Content.Shared._KS14.ScanDiscoverable.Base;

public sealed partial class KsScanDiscoverableSystem : EntitySystem
{
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    /// <summary>
    ///     Treats anything that isnt discoverable, as discovered.
    /// </summary>
    public bool IsDiscovered(EntityUid uid) => !HasComp<KsScanDiscoverableComponent>(uid);
    public bool IsScanner(EntityUid uid) => HasComp<KsDiscoveringScannerComponent>(uid);

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsScanDiscoverableComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.ExamineLoc is not { } examineLoc)
            return;

        using (args.PushKsGroup(nameof(KsScanDiscoverableComponent), KsExaminePriority.Hint))
        {
            args.PushMarkup(Loc.GetString(examineLoc));
        }
    }

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsScanDiscoverableComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled ||
            !IsScanner(args.Used))
            return;

        _metaDataSystem.SetEntityName(entity.Owner, Loc.GetString(entity.Comp.TrueName));

        var discoveredNameComponent = EnsureComp<KsDiscoveredNameComponent>(entity);
        discoveredNameComponent.Name = entity.Comp.TrueName;
        Dirty(entity.Owner, discoveredNameComponent);

        if (entity.Comp.DiscoveryPopupLoc is { } popupLoc)
        {
            _popupSystem.PopupPredicted(
                KsPopupMessage.Create(popupLoc, ("name", KsPopupMessage.Create(entity.Comp.TrueName))),
                entity,
                args.User,
                Filter.PvsExcept(args.User),
                true
            );
        }

        var ev = new KsAfterScanDiscoveringEvent(entity.Comp.TrueName, args);
        RaiseLocalEvent(entity, ref ev);
        RaiseLocalEvent(args.Used, ref ev);

        args.Handled = true;

        RemComp(entity, entity.Comp);
    }
}

/// <summary>
///     After something is discovered, raised on the thing that was discovered and what was used to discover it.
/// </summary>
[ByRefEvent]
public record struct KsAfterScanDiscoveringEvent(string TrueName, InteractUsingEvent InteractUsingEvent);
