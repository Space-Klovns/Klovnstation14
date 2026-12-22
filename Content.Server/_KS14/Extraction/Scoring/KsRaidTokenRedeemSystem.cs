using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Spends a scavenger token used in hand for a share of its sale value, at once and wherever the contractor is.
///         Paid into the ledger the hatch pays into, so it is the same scrip. Server only: the ledger is the server's, and
///         so the popup is sent once, by the server.
/// </summary>
public sealed partial class KsRaidTokenRedeemSystem : EntitySystem
{
    private static readonly LocId RedeemedMessage = "ks-extraction-token-redeemed";
    private static readonly LocId NothingMessage = "ks-extraction-token-redeem-nothing";
    private static readonly LocId NoLedgerMessage = "ks-extraction-token-redeem-closed";

    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private KsSharedRaidLootSystem _lootSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;

    [SubscribeLocalEvent]
    private void OnUseInHand(Entity<KsRaidTokenRedeemComponent> token, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        TryRedeem(token, args.User);
    }

    [SubscribeLocalEvent]
    private void OnGetVerbs(Entity<KsRaidTokenRedeemComponent> token, ref GetVerbsEvent<AlternativeVerb> args)
    {
        // As with using it in hand: a token on the floor or in a crate is not cashed in from where it lies.
        if (!args.CanAccess || !args.CanInteract || !_handsSystem.IsHolding(args.User, token.Owner))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("ks-extraction-token-redeem-verb"),
            Act = () => TryRedeem(token, user),
        });
    }

    /// <summary>
    ///     Pays the user the token's share and spends it. A token that is no loot (nothing to fetch), a user who is no
    ///         contractor, or a round with no ledger gets a popup and keeps the token.
    /// </summary>
    private bool TryRedeem(Entity<KsRaidTokenRedeemComponent> token, EntityUid userUid)
    {
        if (!_bodyQuery.TryComp(userUid, out var bodyComponent) || !_scoringSystem.TryGetLedger(out var ledger))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(NoLedgerMessage), token.Owner, userUid);
            return false;
        }

        var scrip = (int) Math.Floor(_lootSystem.GetSaleValue(token.Owner) * ledger.Comp.SellRate * token.Comp.Fraction);
        if (scrip <= 0)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(NothingMessage, ("item", token.Owner)), token.Owner, userUid);
            return false;
        }

        _scoringSystem.AddScrip(ledger, (userUid, bodyComponent), scrip);

        // Named by its prototype, not the entity: the token is deleted this tick, and a client that formats the popup
        //      after the deletion reaches it would drop a popup that names a deleted entity.
        var itemName = MetaData(token.Owner).EntityPrototype is { } prototype
            ? (object) new KsPopupPrototypeName(prototype.ID)
            : Name(token.Owner);
        _popupSystem.PopupEntity(KsPopupMessage.Create(RedeemedMessage, ("item", itemName), ("scrip", scrip)), userUid, userUid);
        _lootSystem.RemoveLootUnits(token.Owner, _lootSystem.GetLoot(token.Owner));
        QueueDel(token.Owner);
        return true;
    }
}
