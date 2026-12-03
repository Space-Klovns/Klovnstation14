using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     Takes the click on a sell point for itself, on both sides, and predicts what the client can know: that a
///         body that isn't a contractor's is refused. What the item is worth, and so whether it sells, is the server's,
///         since loot stamps and prices live there; the server alone credits scrip.
/// </summary>
public abstract partial class SharedKsRaidSellPointSystem : EntitySystem
{
    protected static readonly LocId ClosedMessage = "ks-extraction-fence-closed";
    protected static readonly LocId RefusedMessage = "ks-extraction-fence-refused";
    protected static readonly LocId SoldMessage = "ks-extraction-fence-sold";

    [Dependency] protected SharedPopupSystem _popupSystem = default!;
    [Dependency] protected SharedAudioSystem _audioSystem = default!;
    [Dependency] protected EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;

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
    ///     The refusal, popup and sound.
    /// </summary>
    /// <param name="predicted">
    ///     Whether the user's client runs this too, and has shown it at once: the server's copy is then matched to it.
    ///         False for a refusal only the server can know, whose sound the server plays to the user as well.
    /// </param>
    protected void Refuse(
        Entity<KsRaidSellPointComponent> sellPoint,
        EntityUid userUid,
        LocId messageKey,
        EntityUid? itemUid = null,
        bool predicted = true)
    {
        var message = itemUid is { } item
            ? KsPopupMessage.Create(messageKey, ("item", item))
            : KsPopupMessage.Create(messageKey);

        _popupSystem.PopupEntity(message, sellPoint.Owner, userUid);

        if (predicted)
            _audioSystem.PlayPredicted(sellPoint.Comp.RefuseSound, sellPoint.Owner, userUid);
        else
            _audioSystem.PlayPvs(sellPoint.Comp.RefuseSound, sellPoint.Owner);
    }

    /// <summary>
    ///     Sells what the user holds. Server only.
    /// </summary>
    protected virtual void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, EntityUid usedUid)
    {
    }
}
