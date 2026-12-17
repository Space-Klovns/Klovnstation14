using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Which rule's ledger is the one in use, and keeping every body's scrip true to it.
/// </summary>
public sealed partial class KsRaidScoringSystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;

    /// <summary>
    ///     The scrip ledger in use (<see cref="KsExtractionRuleSystem.TryGetRuleLedger{T}"/>).
    /// </summary>
    public bool TryGetLedger(out Entity<KsRaidLedgerComponent> ledger)
    {
        return _ruleSystem.TryGetRuleLedger(out ledger);
    }

    [SubscribeLocalEvent]
    private void OnLedgerStartup(Entity<KsRaidLedgerComponent> ledger, ref ComponentStartup args)
    {
        AnnounceLedger();
    }

    [SubscribeLocalEvent]
    private void OnLedgerShutdown(Entity<KsRaidLedgerComponent> ledger, ref ComponentShutdown args)
    {
        AnnounceLedger();
    }

    /// <summary>
    ///     A rule started or ended: the ledger that comes first may be another now.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerOrderChanged(ref KsRaidLedgerOrderChangedEvent args)
    {
        AnnounceLedger();
    }

    /// <summary>
    ///     What the ledger in use charges and pays; none while there is no ledger.
    /// </summary>
    public KsRaidLedgerTerms GetLedgerTerms()
    {
        return TryGetLedger(out var ledger)
            ? new KsRaidLedgerTerms(ledger.Comp.PointsType, ledger.Comp.SellRate)
            : default;
    }

    private void AnnounceLedger()
    {
        var ev = new KsRaidLedgerChangedEvent(GetLedgerTerms());
        RaiseLocalEvent(ref ev);
    }

    /// <summary>
    ///     The ledger in use may be another now: every body's scrip is carried over from it, so what a body shows (and
    ///         what a toll asks of it) is what the ledger would charge.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnLedgerChanged(ref KsRaidLedgerChangedEvent args)
    {
        if (!TryGetLedger(out var ledger))
            return;

        // Every body, paused or not, as the boards: a paused one must stay true to the ledger too.
        var query = AllEntityQuery<KsRaidBodyComponent>();
        while (query.MoveNext(out var bodyUid, out var bodyComponent))
        {
            Mirror(ledger, bodyUid, EnsureEntry(ledger, bodyComponent.UserId));
        }
    }
}
