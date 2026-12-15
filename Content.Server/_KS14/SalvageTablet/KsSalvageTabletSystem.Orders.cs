using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.SalvageTablet;

public sealed partial class KsSalvageTabletSystem
{
    /// <summary>
    ///     Buys the cart with the account's mining points and drops it next to the buyer in a pod. All of it or
    ///         nothing: one product above the account's rank, or a total above its points, refuses the order.
    /// </summary>
    public bool TryOrder(Entity<KsSalvageTabletComponent> tabletEntity, EntityUid buyerUid, Dictionary<ProtoId<KsSalvageProductPrototype>, int> cart)
    {
        if (!TryGetAccount(tabletEntity, out var accountEntity) || cart.Count == 0)
            return false;

        if (_gameTiming.CurTime < accountEntity.Comp.NextOrderTime)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-order-wait"), tabletEntity.Owner, buyerUid);
            return false;
        }

        var rank = GetRank(accountEntity);
        var total = 0;
        var contents = new List<EntProtoId>();
        foreach (var (productId, amount) in cart)
        {
            if (amount <= 0 ||
                amount > tabletEntity.Comp.MaxOrderAmount ||
                !ProtoMan.TryIndex(productId, out var productPrototype) ||
                productPrototype.MinRank > rank)
            {
                _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-order-refused"), tabletEntity.Owner, buyerUid);
                return false;
            }

            total += productPrototype.Cost * amount;
            for (var unit = 0; unit < amount; unit++)
            {
                contents.Add(productPrototype.Entity);
            }
        }

        if (total > accountEntity.Comp.Points)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-order-too-expensive"), tabletEntity.Owner, buyerUid);
            return false;
        }

        accountEntity.Comp.Points -= total;
        accountEntity.Comp.NextOrderTime = _gameTiming.CurTime + tabletEntity.Comp.OrderCooldown;

        // Beside the buyer, not on top of them. Mover coordinates, so a buyer inside a locker or a mech still gets the
        //      pod beside whatever holds them, rather than inside it.
        var dropCoordinates = _transformSystem.GetMoverCoordinates(buyerUid).Offset(_random.NextAngle().ToVec() * tabletEntity.Comp.PodDistance);
        _supplyPodSystem.SpawnPodWithContents(tabletEntity.Comp.PodPrototype, dropCoordinates, contents);

        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-order-sent"), tabletEntity.Owner, buyerUid, type: PopupType.Medium);
        UpdateUis(accountEntity);
        return true;
    }

    /// <summary>
    ///     Every open tablet shows the silo, so a change to it refreshes them all.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSiloReportChanged(ref KsSiloReportChangedEvent args)
    {
        var tabletEnumerator = EntityQueryEnumerator<KsSalvageTabletComponent>();
        while (tabletEnumerator.MoveNext(out var tabletUid, out var tabletComponent))
        {
            UpdateUi((tabletUid, tabletComponent));
        }
    }

    [SubscribeLocalEvent]
    private void OnOrderMessage(EntityUid uid, KsSalvageTabletComponent component, KsSalvageTabletOrderMessage args)
    {
        var accepted = TryOrder((uid, component), args.Actor, args.Cart);
        _userInterfaceSystem.ServerSendUiMessage(uid, KsSalvageTabletUiKey.Key, new KsSalvageTabletOrderResultMessage(accepted), args.Actor);
    }
}
