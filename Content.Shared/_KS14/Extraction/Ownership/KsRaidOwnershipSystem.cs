using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Strip.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameStates;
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
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<KsRaidLastHolderComponent> _lastHolderQuery = default!;

    /// <summary>
    ///     <see cref="KsCCVars.ExtractionNewLifeRule"/>: whether items are stamped and the stamps refuse anything.
    /// </summary>
    private bool _newLifeRule;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ExtractionNewLifeRule, value => _newLifeRule = value, invokeImmediately: true);
    }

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
        if (_netManager.IsClient || !_newLifeRule)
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
        return _newLifeRule
               && actorUid != body.Owner
               && _bodyQuery.TryComp(actorUid, out var actorBodyComponent)
               && IsSamePlayer(actorBodyComponent, body.Comp);
    }

    /// <summary>
    ///     Whether two bodies are the same player's. A client knows only its own player's bodies, so it answers for
    ///         those alone, which is all it predicts: its own player's actions.
    /// </summary>
    private bool IsSamePlayer(KsRaidBodyComponent firstBodyComponent, KsRaidBodyComponent secondBodyComponent)
    {
        if (_netManager.IsClient)
            return firstBodyComponent.IsLocalPlayers && secondBodyComponent.IsLocalPlayers;

        return firstBodyComponent.UserId == secondBodyComponent.UserId;
    }

    /// <summary>
    ///     Whether the item's last holder was a body of the receiver's player. On a client, as <see cref="IsSamePlayer"/>.
    /// </summary>
    private bool IsHeldBySamePlayer(KsRaidLastHolderComponent lastHolderComponent, KsRaidBodyComponent receiverBodyComponent)
    {
        if (_netManager.IsClient)
            return lastHolderComponent.HeldByLocalPlayer && receiverBodyComponent.IsLocalPlayers;

        return lastHolderComponent.UserId == receiverBodyComponent.UserId;
    }

    /// <summary>
    ///     Whether the item, or anything it sits inside, belongs to the receiver's player through another body.
    /// </summary>
    public bool IsForbidden(EntityUid itemUid, Entity<KsRaidBodyComponent> receiver)
    {
        if (!_newLifeRule)
            return false;

        var node = itemUid;
        while (node != receiver.Owner)
        {
            if (_bodyQuery.TryComp(node, out var nodeBodyComponent) && IsSamePlayer(nodeBodyComponent, receiver.Comp))
                return true;

            if (_lastHolderQuery.TryComp(node, out var lastHolderComponent)
                && IsHeldBySamePlayer(lastHolderComponent, receiver.Comp)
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

    /// <summary>
    ///     Each player is sent whether the body is theirs. The answer is about the player's account, which the body
    ///         keeps for good, and not about the body they are in, so it can't go stale when they change body.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnBodyGetState(Entity<KsRaidBodyComponent> body, ref ComponentGetState args)
    {
        // A replay (no player) is told nobody's.
        var isMine = args.Player is { } session && session.UserId == body.Comp.UserId;
        args.State = new KsRaidBodyComponentState(isMine);
    }

    [SubscribeLocalEvent]
    private void OnBodyHandleState(Entity<KsRaidBodyComponent> body, ref ComponentHandleState args)
    {
        if (args.Current is not KsRaidBodyComponentState state)
            return;

        body.Comp.IsLocalPlayers = state.IsMine;
    }

    /// <summary>
    ///     Each player is sent whether one of their own bodies held the item last, and which; about anyone else's, nothing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLastHolderGetState(Entity<KsRaidLastHolderComponent> item, ref ComponentGetState args)
    {
        var heldByMe = args.Player is { } session && session.UserId == item.Comp.UserId;

        // A deleted body goes as none, which is still not the receiver.
        NetEntity? bodyNetEntity = null;
        if (heldByMe && item.Comp.BodyUid is { } bodyUid && TryGetNetEntity(bodyUid, out var netEntity))
            bodyNetEntity = netEntity;

        args.State = new KsRaidLastHolderComponentState(heldByMe, bodyNetEntity);
    }

    [SubscribeLocalEvent]
    private void OnLastHolderHandleState(Entity<KsRaidLastHolderComponent> item, ref ComponentHandleState args)
    {
        if (args.Current is not KsRaidLastHolderComponentState state)
            return;

        item.Comp.HeldByLocalPlayer = state.HeldByMe;
        item.Comp.BodyUid = EnsureEntity<KsRaidLastHolderComponent>(state.BodyNetEntity, item.Owner);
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
