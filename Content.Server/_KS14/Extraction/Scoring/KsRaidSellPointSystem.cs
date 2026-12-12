using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     The server's side of the hatch: keeps each hatch's rate on the round's ledger, so clients know whether and how
///         much it pays, and credits the scrip of a sale the shared system makes.
/// </summary>
public sealed partial class KsRaidSellPointSystem : SharedKsRaidSellPointSystem
{
    [Dependency] private KsRaidScoringSystem _scoringSystem = default!;

    protected override void Credit(Entity<KsRaidSellPointComponent> sellPoint, EntityUid userUid, int scrip)
    {
        // The hatch's rate is the ledger's, so there is one; the shared handler has checked the user is a body.
        if (!_scoringSystem.TryGetLedger(out var ledger) || !_bodyQuery.TryComp(userUid, out var bodyComponent))
            return;

        _scoringSystem.AddScrip(ledger, (userUid, bodyComponent), scrip);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidSellPointComponent> sellPoint, ref MapInitEvent args)
    {
        if (_scoringSystem.TryGetLedger(out var ledger))
            SetLedgerTerms(sellPoint, ledger.Comp.SellRate, ledger.Comp.PointsType);
        else
            SetLedgerTerms(sellPoint, sellRate: null, pointsType: null);
    }

    /// <summary>
    ///     A ledger started or went, or a rule started or ended: every hatch takes the terms of the ledger now in use.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        if (_scoringSystem.TryGetLedger(out var ledger))
            RefreshAll(ledger.Comp.SellRate, ledger.Comp.PointsType);
        else
            RefreshAll(sellRate: null, pointsType: null);
    }

    private void RefreshAll(float? sellRate, string? pointsType)
    {
        var query = EntityQueryEnumerator<KsRaidSellPointComponent>();
        while (query.MoveNext(out var sellPointUid, out var sellPointComponent))
        {
            SetLedgerTerms((sellPointUid, sellPointComponent), sellRate, pointsType);
        }
    }
}
