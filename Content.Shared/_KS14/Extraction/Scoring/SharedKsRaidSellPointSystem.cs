using System.Linq;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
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

        TrySell(sellPoint, args.User, args.Used);
    }

    /// <summary>
    ///     Sets the rate the hatch pays, or closes it with null. Server: it follows the ledger.
    /// </summary>
    protected void SetSellRate(Entity<KsRaidSellPointComponent> sellPoint, float? sellRate)
    {
        if (sellPoint.Comp.SellRate == sellRate)
            return;

        sellPoint.Comp.SellRate = sellRate;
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

    private void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, EntityUid usedUid)
    {
        if (sellPoint.Comp.SellRate is not { } sellRate)
        {
            Refuse(sellPoint, userUid, ClosedMessage);
            return;
        }

        // Contents first, so a container is emptied before it is itself disposed of.
        var sellable = new List<EntityUid>();
        CollectBottomUp(usedUid, sellable);

        var value = 0d;
        foreach (var sellableUid in sellable)
        {
            value += _lootSystem.GetUnitPrice(sellableUid) * _lootSystem.GetLoot(sellableUid);
        }

        if (value <= 0)
        {
            Refuse(sellPoint, userUid, RefusedMessage, itemUid: usedUid);
            return;
        }

        var scrip = (int) Math.Floor(value * sellRate);
        Credit(sellPoint, userUid, scrip);

        // Named before the item is gone.
        _popupSystem.PopupEntity(KsPopupMessage.Create(SoldMessage, ("item", usedUid), ("scrip", scrip)), sellPoint.Owner, userUid);
        _audioSystem.PlayPredicted(sellPoint.Comp.SellSound, sellPoint.Owner, userUid);

        foreach (var sellableUid in sellable)
        {
            Dispose(sellableUid, userUid);
        }
    }

    /// <summary>
    ///     What was sold earlier this tick is only queued for deletion (on the client, detached), still in its
    ///         container: it is left out, so it is not paid for twice.
    /// </summary>
    private void CollectBottomUp(EntityUid uid, List<EntityUid> collected)
    {
        if (EntityManager.IsQueuedForDeletion(uid))
            return;

        if (_containerManagerQuery.TryComp(uid, out var containerManagerComponent))
        {
            foreach (var container in _containerSystem.GetAllContainers(uid, containerManager: containerManagerComponent))
            {
                foreach (var containedUid in container.ContainedEntities)
                {
                    CollectBottomUp(containedUid, collected);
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
