using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Extraction.Exits;

/// <summary>
///     The server's side of the toll gate: keeps each gate's scrip key on the round's ledger, so clients know whether and
///         what it takes, and takes the price from a contractor it has let through.
/// </summary>
public sealed partial class KsExtractionTollSystem : SharedKsExtractionTollSystem
{
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsExtractionTollComponent> toll, ref MapInitEvent args)
    {
        SetLedgerTerms(toll, _scoringSystem.TryGetLedger(out var ledger) ? ledger.Comp.PointsType : null);
    }

    /// <summary>
    ///     A ledger started or went, or a rule started or ended: every gate takes the key of the ledger now in use.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        var pointsType = _scoringSystem.TryGetLedger(out var ledger) ? ledger.Comp.PointsType : null;

        var query = EntityQueryEnumerator<KsExtractionTollComponent>();
        while (query.MoveNext(out var tollUid, out var tollComponent))
        {
            SetLedgerTerms((tollUid, tollComponent), pointsType);
        }
    }

    /// <summary>
    ///     The contractor is through: they pay. The gate asked before they went, in the same tick, so the price is there.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnPointUsed(Entity<KsExtractionTollComponent> toll, ref KsExtractionPointUsedEvent args)
    {
        if (!_scoringSystem.TryGetLedger(out var ledger) || !_bodyQuery.TryComp(args.MobUid, out var bodyComponent))
            return;

        if (!_scoringSystem.TrySpendScrip(ledger, (args.MobUid, bodyComponent), toll.Comp.Price))
        {
            Log.Error($"The toll gate {ToPrettyString(toll)} let {ToPrettyString(args.MobUid)} through, who could not pay {toll.Comp.Price}");
            return;
        }

        _popupSystem.PopupEntity(KsPopupMessage.Create(toll.Comp.AcceptedMessage, ("price", toll.Comp.Price)), args.MobUid, args.MobUid);
        _audioSystem.PlayPvs(toll.Comp.AcceptedSound, args.MobUid);
    }
}
