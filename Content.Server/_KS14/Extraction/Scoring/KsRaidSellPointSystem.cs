using System.Linq;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Audio.Systems;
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
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedStackSystem _stackSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<StackComponent> _stackQuery = default!;
    [Dependency] private EntityQuery<ContainerManagerComponent> _containerManagerQuery = default!;

    protected override void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, EntityUid usedUid)
    {
        if (!_scoringSystem.TryGetLedger(out var ledger))
        {
            RefuseUnpredicted(sellPoint, userUid, ClosedMessage);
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
            RefuseUnpredicted(sellPoint, userUid, RefusedMessage, usedUid);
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
    ///     A refusal only the server can know, which the client has not shown: the sound goes to everyone near.
    /// </summary>
    private void RefuseUnpredicted(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, string messageKey, EntityUid? itemUid = null)
    {
        var message = itemUid is { } item
            ? KsPopupMessage.Create(messageKey, ("item", item))
            : KsPopupMessage.Create(messageKey);

        _popupSystem.PopupEntity(message, sellPoint.Owner, userUid);
        _audioSystem.PlayPvs(sellPoint.Comp.RefuseSound, sellPoint.Owner);
    }

    private void CollectBottomUp(EntityUid uid, List<EntityUid> collected)
    {
        if (_containerManagerQuery.TryComp(uid, out var containerManager))
        {
            foreach (var container in _containerSystem.GetAllContainers(uid, containerManager))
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

        if (_containerManagerQuery.TryComp(uid, out var containerManager))
        {
            foreach (var container in _containerSystem.GetAllContainers(uid, containerManager))
            {
                foreach (var containedUid in container.ContainedEntities.ToArray())
                {
                    if (!EntityManager.IsQueuedForDeletion(containedUid))
                        _transformSystem.DropNextTo(containedUid, userUid);
                }
            }
        }

        QueueDel(uid);
    }
}
