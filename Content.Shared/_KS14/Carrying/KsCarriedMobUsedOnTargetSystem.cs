using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;

namespace Content.Shared._KS14.Carrying;

/// <summary>
///     Lets a target intercept a use click made with a fireman-carried mob's virtual item before the virtual item
///         swallows it.
/// </summary>
public sealed partial class KsCarriedMobUsedOnTargetSystem : EntitySystem
{
    // Before SharedVirtualItemSystem, which otherwise handles the interaction and swallows it.
    [SubscribeLocalEvent(before: [typeof(SharedVirtualItemSystem)])]
    private void OnBeforeRangedInteract(EntityUid uid,
        KsCarriedMobVirtualItemComponent component,
        BeforeRangedInteractEvent args)
    {
        if (args.Handled || args.Target is not { } target)
            return;

        if (!TryComp<VirtualItemComponent>(uid, out var virtualItem) ||
            !HasComp<KsBeingCarriedComponent>(virtualItem.BlockingEntity))
        {
            return;
        }

        var use = new KsCarriedMobUsedOnTargetEvent(virtualItem.BlockingEntity, args.User);
        RaiseLocalEvent(target, ref use);
        if (use.Handled)
            args.Handled = true;
    }
}
