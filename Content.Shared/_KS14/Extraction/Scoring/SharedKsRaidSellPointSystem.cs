using System.Linq;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Shared.UserInterface;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     Buys raid loot at the hatch, on both sides: the loot stamps and the hatch's rate are networked, so the client
///         works out the same sale and shows it at once (the item gone, the popup, the sound). The server alone
///         credits scrip, in <see cref="Credit"/>. Only units stamped as loot sell: what a contractor brought in with
///         them, and what is not worth anything, is pushed back.
/// </summary>
public abstract partial class SharedKsRaidSellPointSystem : EntitySystem
{
    protected static readonly LocId ClosedMessage = "ks-extraction-fence-closed";
    protected static readonly LocId RefusedMessage = "ks-extraction-fence-refused";
    protected static readonly LocId SoldMessage = "ks-extraction-fence-sold";
    protected static readonly LocId SoldManyMessage = "ks-extraction-fence-sold-many";
    protected static readonly LocId SoldBountyMessage = "ks-extraction-fence-sold-bounty";
    protected static readonly LocId RefusedNoneMessage = "ks-extraction-fence-refused-none";
    protected static readonly LocId RefusedTooManyMessage = "ks-extraction-fence-refused-too-many";
    protected static readonly LocId NotContractorMessage = "ks-extraction-fence-not-contractor";

    /// <summary>
    ///     The most items one message may name; a longer one is refused whole. The window names only the outermost
    ///         rows, as a bag sells with what is in it, so only a forged or very odd load comes near it.
    /// </summary>
    public const int MaxSellItems = 512;

    [Dependency] private SharedKsRaidLootSystem _lootSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedStackSystem _stackSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] protected EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsRaidSellPointComponent> sellPoint, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (!_bodyQuery.HasComp(args.User))
        {
            Refuse(sellPoint, args.User, RefusedMessage, itemUid: args.Used);
            return;
        }

        TrySell(sellPoint, args.User, [args.Used]);
    }

    [SubscribeLocalEvent]
    private void OnOpenAttempt(Entity<KsRaidSellPointComponent> sellPoint, ref ActivatableUIOpenAttemptEvent args)
    {
        if (_bodyQuery.HasComp(args.User))
            return;

        args.Cancel();
        if (!args.Silent)
            _popupSystem.PopupEntity(KsPopupMessage.Create(NotContractorMessage), sellPoint.Owner, args.User);
    }

    /// <summary>
    ///     The sender picked items to sell. Everything in the message is the client's say-so, so it is checked here:
    ///         a contractor, a bounded list, and only what they carry (<see cref="SharedKsRaidLootSystem.CollectCarried"/>).
    ///         What isn't carried (another's, off the floor, an implant) or was sold already this tick is dropped.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSellMessage(Entity<KsRaidSellPointComponent> sellPoint, ref KsRaidSellPointSellMessage args)
    {
        var userUid = args.Actor;
        if (!_bodyQuery.HasComp(userUid))
        {
            Refuse(sellPoint, userUid, NotContractorMessage);
            return;
        }

        if (args.Items.Count > MaxSellItems)
        {
            Refuse(sellPoint, userUid, RefusedTooManyMessage);
            return;
        }

        var carried = new List<KsRaidCarriedItem>();
        _lootSystem.CollectCarried(userUid, carried);
        var carriedSet = new HashSet<EntityUid>(carried.Count);
        foreach (var carriedItem in carried)
        {
            carriedSet.Add(carriedItem.Uid);
        }

        var roots = new List<EntityUid>();
        var named = new HashSet<EntityUid>();
        foreach (var netEntity in args.Items)
        {
            if (TryGetEntity(netEntity, out var rootUid) && carriedSet.Contains(rootUid.Value) && named.Add(rootUid.Value))
                roots.Add(rootUid.Value);
        }

        TrySell(sellPoint, userUid, roots);
    }

    /// <summary>
    ///     Sets the rate the hatch pays and the key of the scrip it pays into, or closes it with a null rate. Server:
    ///         they follow the ledger.
    /// </summary>
    protected void SetLedgerTerms(Entity<KsRaidSellPointComponent> sellPoint, float? sellRate, string? pointsType)
    {
        if (sellPoint.Comp.SellRate == sellRate && sellPoint.Comp.PointsType == pointsType)
            return;

        sellPoint.Comp.SellRate = sellRate;
        sellPoint.Comp.PointsType = pointsType;
        Dirty(sellPoint);
    }

    /// <summary>
    ///     Pays the seller. Server only: the ledger is the server's.
    /// </summary>
    protected virtual void Credit(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, int scrip)
    {
    }

    private void Refuse(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, LocId messageKey, EntityUid? itemUid = null)
    {
        var message = itemUid is { } item
            ? KsPopupMessage.Create(messageKey, ("item", item))
            : KsPopupMessage.Create(messageKey);

        _popupSystem.PopupEntity(message, sellPoint.Owner, userUid);
        _audioSystem.PlayPredicted(sellPoint.Comp.RefuseSound, sellPoint.Owner, userUid);
    }

    /// <summary>
    ///     Buys the roots and everything loot inside them, in one sale: one sum, one credit, one popup, one sound. A
    ///         root inside another root, or named twice, is bought once. What the sale is worth beyond the prices is
    ///         asked of whoever listens (<see cref="KsRaidGetSaleBonusEvent"/>), and they are told it was paid
    ///         (<see cref="KsRaidSoldEvent"/>) before the items go.
    /// </summary>
    private void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, IReadOnlyList<EntityUid> roots)
    {
        if (sellPoint.Comp.SellRate is not { } sellRate)
        {
            Refuse(sellPoint, userUid, ClosedMessage);
            return;
        }

        // Contents first, so a container is emptied before it is itself disposed of.
        var sellable = new List<EntityUid>();
        var visited = new HashSet<EntityUid>();
        foreach (var rootUid in roots)
        {
            CollectBottomUp(rootUid, sellable, visited);
        }

        var value = 0d;
        var itemCount = 0;
        foreach (var sellableUid in sellable)
        {
            var saleValue = _lootSystem.GetSaleValue(sellableUid);
            value += saleValue;
            if (saleValue > 0)
                itemCount++;
        }

        if (value <= 0)
        {
            if (roots.Count == 1)
                Refuse(sellPoint, userUid, RefusedMessage, itemUid: roots[0]);
            else
                Refuse(sellPoint, userUid, RefusedNoneMessage);

            return;
        }

        var soldItems = CollectSoldItems(sellable);
        var bonusEv = new KsRaidGetSaleBonusEvent(userUid, soldItems);
        RaiseLocalEvent(sellPoint.Owner, ref bonusEv);

        var scrip = (int) Math.Floor((value + bonusEv.BonusValue) * sellRate);
        Credit(sellPoint, userUid, scrip);

        // Named before the item is gone.
        var bonusScrip = scrip - (int) Math.Floor(value * sellRate);
        ShowSale(sellPoint, userUid, roots, itemCount, scrip, bonusScrip);

        var soldEv = new KsRaidSoldEvent(userUid, soldItems, scrip);
        RaiseLocalEvent(sellPoint.Owner, ref soldEv);

        foreach (var sellableUid in sellable)
        {
            Dispose(sellableUid, userUid);
        }
    }

    /// <summary>
    ///     The popup and sound of a sale that was paid. A bounty on the board changes both: it is a find, not a sale.
    /// </summary>
    private void ShowSale(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, IReadOnlyList<EntityUid> roots, int itemCount, int scrip, int bonusScrip)
    {
        var message = bonusScrip > 0
            ? KsPopupMessage.Create(SoldBountyMessage, ("scrip", scrip), ("bonus", bonusScrip))
            : roots.Count == 1
                ? KsPopupMessage.Create(SoldMessage, ("item", roots[0]), ("scrip", scrip))
                : KsPopupMessage.Create(SoldManyMessage, ("count", itemCount), ("scrip", scrip));
        _popupSystem.PopupEntity(message, sellPoint.Owner, userUid);
        _audioSystem.PlayPredicted(sellPoint.Comp.SellSound, sellPoint.Owner, userUid);

        if (bonusScrip > 0)
            _audioSystem.PlayPredicted(sellPoint.Comp.BountySound, sellPoint.Owner, userUid);
    }

    /// <summary>
    ///     What each entity of the sale sells, read before anything is spent.
    /// </summary>
    private List<KsRaidSoldItem> CollectSoldItems(List<EntityUid> sellable)
    {
        var soldItems = new List<KsRaidSoldItem>(sellable.Count);
        foreach (var sellableUid in sellable)
        {
            var units = _lootSystem.GetLoot(sellableUid);
            if (units <= 0)
                continue;

            soldItems.Add(new KsRaidSoldItem(
                sellableUid,
                MetaData(sellableUid).EntityPrototype?.ID,
                units,
                _lootSystem.GetUnitPrice(sellableUid),
                _lootSystem.GetRaidIndex(sellableUid)));
        }

        return soldItems;
    }

    /// <summary>
    ///     What was sold earlier this tick is only queued for deletion (on the client, detached), still in its
    ///         container: it is left out, so it is not paid for twice. <paramref name="visited"/> spans the roots of one
    ///         sale, so an entity reached from two of them is collected once.
    /// </summary>
    private void CollectBottomUp(EntityUid uid, List<EntityUid> collected, HashSet<EntityUid> visited)
    {
        // Already taken through another root (a bag and what is in it): once is all it pays.
        if (EntityManager.IsQueuedForDeletion(uid) || !visited.Add(uid))
            return;

        if (_containerManagerQuery.TryComp(uid, out var containerManagerComponent))
        {
            foreach (var container in _containerSystem.GetAllContainers(uid, containerManager: containerManagerComponent))
            {
                foreach (var containedUid in container.ContainedEntities)
                {
                    CollectBottomUp(containedUid, collected, visited);
                }
            }
        }

        collected.Add(uid);
    }

    /// <summary>
    ///     Takes the loot out of the entity: sells all of it, or the loot units of a stack that has others. What it
    ///         holds that isn't going is put down beside the seller.
    /// </summary>
    private void Dispose(EntityUid uid, EntityUid userUid)
    {
        var loot = _lootSystem.GetLoot(uid);
        if (loot <= 0)
            return;

        if (_stackQuery.TryComp(uid, out var stackComponent) && loot < stackComponent.Count)
        {
            _stackSystem.SetCount((uid, stackComponent), stackComponent.Count - loot);
            _lootSystem.RemoveLootUnits(uid, loot);
            return;
        }

        if (_containerManagerQuery.TryComp(uid, out var containerManagerComponent))
        {
            foreach (var container in _containerSystem.GetAllContainers(uid, containerManager: containerManagerComponent))
            {
                foreach (var containedUid in container.ContainedEntities.ToArray())
                {
                    if (!EntityManager.IsQueuedForDeletion(containedUid))
                        _transformSystem.DropNextTo(containedUid, userUid);
                }
            }
        }

        // Its loot is spent now, not when the deletion lands at the end of the tick.
        _lootSystem.RemoveLootUnits(uid, loot);
        PredictedQueueDel(uid);
    }
}
