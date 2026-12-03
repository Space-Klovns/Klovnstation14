using System.Linq;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Stacks;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Buys raid loot at the hatch. Only units stamped as loot sell: what a contractor brought in with them, and what
///         is not worth anything, is pushed back.
/// </summary>
public sealed partial class KsRaidSellPointSystem : SharedKsRaidSellPointSystem
{
    [Dependency] private KsRaidLootSystem _lootSystem = default!;
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedStackSystem _stackSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;

    protected override void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, EntityUid usedUid)
    {
        if (!_scoringSystem.TryGetLedger(out var ledger))
        {
            Refuse(sellPoint, userUid, ClosedMessage, predicted: false);
            return;
        }

        // The shared handler has checked the user is a contractor's body.
        var bodyComponent = _bodyQuery.Comp(userUid);

        // Contents first, so a container is emptied before it is itself disposed of.
        var sellable = new List<EntityUid>();
        CollectBottomUp(usedUid, sellable);

        var value = 0d;
        foreach (var sellableUid in sellable)
        {
            var loot = _lootSystem.GetLoot(sellableUid);
            if (loot > 0)
                value += _lootSystem.GetUnitPrice(sellableUid) * loot;
        }

        if (value <= 0)
        {
            Refuse(sellPoint, userUid, RefusedMessage, itemUid: usedUid, predicted: false);
            return;
        }

        var scrip = (int) Math.Floor(value * ledger.Comp.SellRate);
        _scoringSystem.AddScrip(ledger, (userUid, bodyComponent), scrip);

        // Named before the item is gone.
        _popupSystem.PopupEntity(KsPopupMessage.Create(SoldMessage, ("item", usedUid), ("scrip", scrip)), sellPoint.Owner, userUid);
        _audioSystem.PlayPvs(sellPoint.Comp.SellSound, sellPoint.Owner);

        foreach (var sellableUid in sellable)
        {
            Dispose(sellableUid, userUid);
        }
    }

    /// <summary>
    ///     What was sold earlier this tick is only queued for deletion, still in its container: it is left out.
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
        QueueDel(uid);
    }
}
