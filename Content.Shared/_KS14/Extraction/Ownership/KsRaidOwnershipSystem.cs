using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Strip.Components;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Extraction.Ownership;

/// <summary>
///     Keeps a player from taking back, in a new body, what an earlier body of theirs held or wore. Checks only: the
///         server's <c>KsRaidOwnershipTagSystem</c> decides who gets a body and stamps the items.
/// </summary>
public sealed partial class KsRaidOwnershipSystem : EntitySystem
{
    public static readonly LocId RefuseStripKey = "ks-extraction-ownership-refuse-strip";
    public static readonly LocId RefusePickupKey = "ks-extraction-ownership-refuse-pickup";

    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsRaidLastHolderComponent> _lastHolderQuery = default!;

    /// <summary>
    ///     Gives a body to a player. Server only.
    /// </summary>
    public void SetOwner(EntityUid bodyUid, NetUserId userId)
    {
        var bodyComponent = EnsureComp<KsRaidBodyComponent>(bodyUid);
        bodyComponent.UserId = userId;
        Dirty(bodyUid, bodyComponent);

        var ev = new KsRaidBodyAssignedEvent(bodyUid, userId);
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     Records that <paramref name="body"/> held or wore the item. Does nothing on the client.
    /// </summary>
    public void Stamp(EntityUid itemUid, Entity<KsRaidBodyComponent> body)
    {
        if (_netManager.IsClient)
            return;

        var lastHolderComponent = EnsureComp<KsRaidLastHolderComponent>(itemUid);
        if (lastHolderComponent.BodyUid == body.Owner && lastHolderComponent.UserId == body.Comp.UserId)
            return;

        lastHolderComponent.BodyUid = body.Owner;
        lastHolderComponent.UserId = body.Comp.UserId;
        Dirty(itemUid, lastHolderComponent);
    }

    /// <summary>
    ///     Whether the actor is another body of the same player as <paramref name="body"/>.
    /// </summary>
    public bool IsOtherSelf(EntityUid actorUid, Entity<KsRaidBodyComponent> body)
    {
        return actorUid != body.Owner
               && _bodyQuery.TryComp(actorUid, out var actorBodyComponent)
               && actorBodyComponent.UserId == body.Comp.UserId;
    }

    /// <summary>
    ///     Whether the item, or anything it sits inside, belongs to the receiver's player through another body.
    /// </summary>
    public bool IsForbidden(EntityUid itemUid, Entity<KsRaidBodyComponent> receiver)
    {
        var node = itemUid;
        while (node != receiver.Owner)
        {
            if (_bodyQuery.TryComp(node, out var nodeBodyComponent) && nodeBodyComponent.UserId == receiver.Comp.UserId)
                return true;

            if (_lastHolderQuery.TryComp(node, out var lastHolderComponent)
                && lastHolderComponent.UserId == receiver.Comp.UserId
                && lastHolderComponent.BodyUid != receiver.Owner)
                return true;

            if (!_containerSystem.TryGetContainingContainer(node, out var container))
                break;

            node = container.Owner;
        }

        return false;
    }

    /// <summary>
    ///     The first raid body at or above the container's owner.
    /// </summary>
    public bool TryGetReceiver(BaseContainer container, [NotNullWhen(true)] out Entity<KsRaidBodyComponent> receiver)
    {
        var node = container.Owner;
        while (true)
        {
            if (_bodyQuery.TryComp(node, out var bodyComponent))
            {
                receiver = (node, bodyComponent);
                return true;
            }

            if (!_containerSystem.TryGetContainingContainer(node, out var parent))
            {
                receiver = default;
                return false;
            }

            node = parent.Owner;
        }
    }

    [SubscribeLocalEvent]
    private void OnStripAttempt(Entity<KsRaidBodyComponent> body, ref BoundUserInterfaceMessageAttempt args)
    {
        // Opening the menu to look is allowed; only the buttons that take something are refused.
        if (args.UiKey is not StrippingUiKey
            || args.Message is not (StrippingSlotButtonPressed or StrippingEnsnareButtonPressed)
            || !IsOtherSelf(args.Actor, body))
            return;

        args.Cancel();
        _popupSystem.PopupCursor(KsPopupMessage.Create(RefuseStripKey), args.Actor);
    }

    // Class event: the engine has Entity<T> handlers only for ref events (RA0054), so this keeps the (uid, component, args) shape.
    [SubscribeLocalEvent]
    private void OnUnequipTargetAttempt(EntityUid uid, KsRaidBodyComponent component, IsUnequippingTargetAttemptEvent args)
    {
        if (!IsOtherSelf(args.User, (uid, component)))
            return;

        args.Cancel();
        args.Reason = RefuseStripKey;
    }

    // Class event, see above.
    [SubscribeLocalEvent]
    private void OnPickupAttempt(EntityUid uid, KsRaidBodyComponent component, PickupAttemptEvent args)
    {
        if (!IsForbidden(args.Item, (uid, component)))
            return;

        args.Cancel();

        // Building the pickup verb asks with showPopup false.
        if (args.ShowPopup)
            _popupSystem.PopupEntity(KsPopupMessage.Create(RefusePickupKey, ("item", args.Item)), uid, uid);
    }

    // Class event, see above. Backstop for every route into this body's hands and slots.
    [SubscribeLocalEvent]
    private void OnInsertingAttempt(EntityUid uid, KsRaidBodyComponent component, ContainerIsInsertingAttemptEvent args)
    {
        if (IsForbidden(args.EntityUid, (uid, component)))
            args.Cancel();
    }

    // Class event, see above. Bag quick-insert, area-insert and storage-to-storage moves.
    [SubscribeLocalEvent]
    private void OnGettingInsertedAttempt(EntityUid uid, KsRaidLastHolderComponent component, ContainerGettingInsertedAttemptEvent args)
    {
        if (TryGetReceiver(args.Container, out var receiver) && IsForbidden(uid, receiver))
            args.Cancel();
    }
}
