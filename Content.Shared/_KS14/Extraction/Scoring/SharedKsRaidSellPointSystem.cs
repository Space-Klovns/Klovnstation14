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
    public const string ClosedMessage = "ks-extraction-fence-closed";
    public const string RefusedMessage = "ks-extraction-fence-refused";
    public const string SoldMessage = "ks-extraction-fence-sold";

    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsRaidSellPointComponent> sellPoint, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;

        if (!_bodyQuery.HasComp(args.User))
        {
            Refuse(sellPoint, args.User, RefusedMessage, args.Used);
            return;
        }

        TrySell(sellPoint, args.User, args.Used);
    }

    /// <summary>
    ///     The refusal, popup and sound. Predicted: called from both sides, the server's copy is matched to the client's.
    /// </summary>
    protected void Refuse(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, string messageKey, EntityUid? itemUid = null)
    {
        var message = itemUid is { } item
            ? KsPopupMessage.Create(messageKey, ("item", item))
            : KsPopupMessage.Create(messageKey);

        _popupSystem.PopupEntity(message, sellPoint.Owner, userUid);
        _audioSystem.PlayPredicted(sellPoint.Comp.RefuseSound, sellPoint.Owner, userUid);
    }

    /// <summary>
    ///     Sells what the user holds. Server only.
    /// </summary>
    protected virtual void TrySell(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, EntityUid usedUid)
    {
    }
}
