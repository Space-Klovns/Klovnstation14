using Content.Server._KS14.Extraction.Events;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking.Components;

namespace Content.Server._KS14.Extraction.Scoring;

/// <summary>
///     Which rule's ledger is the one in use, and keeping every body's scrip true to it.
/// </summary>
public sealed partial class KsRaidScoringSystem
{
    [Dependency] private EntityQuery<ActiveGameRuleComponent> _activeRuleQuery = default!;
    [Dependency] private EntityQuery<GameRuleComponent> _gameRuleQuery = default!;

    /// <summary>
    ///     The scrip ledger in use (<see cref="TryGetRuleLedger{T}"/>).
    /// </summary>
    public bool TryGetLedger(out Entity<KsRaidLedgerComponent> ledger)
    {
        return TryGetRuleLedger(out ledger);
    }

    /// <summary>
    ///     The ledger of kind <typeparamref name="T"/> to use, on a rule's entity: the running rule's, else the one of
    ///         the rule that started last (only one runs at a time, so that is the one that ended last; an ended rule
    ///         keeps its ledger), of two started in one tick the one spawned later. A rule added but never started
    ///         counts as started first. One going out is skipped.
    ///         Asks the rule's entity, not the rule system, which this does not know.
    /// </summary>
    public bool TryGetRuleLedger<T>(out Entity<T> ledger) where T : IComponent
    {
        ledger = default;
        var found = false;
        var latestActivatedAt = TimeSpan.Zero;
        var latestUid = EntityUid.Invalid;

        var query = EntityQueryEnumerator<T>();
        while (query.MoveNext(out var ledgerUid, out var ledgerComponent))
        {
            if (ledgerComponent.LifeStage >= ComponentLifeStage.Stopping)
                continue;

            if (_activeRuleQuery.HasComp(ledgerUid))
            {
                ledger = (ledgerUid, ledgerComponent);
                return true;
            }

            var activatedAt = _gameRuleQuery.CompOrNull(ledgerUid)?.ActivatedAt ?? TimeSpan.Zero;

            // Entity ids only grow, so the greater was spawned later.
            if (found && (activatedAt < latestActivatedAt || activatedAt == latestActivatedAt && ledgerUid.Id < latestUid.Id))
                continue;

            ledger = (ledgerUid, ledgerComponent);
            latestActivatedAt = activatedAt;
            latestUid = ledgerUid;
            found = true;
        }

        return found;
    }

    [SubscribeLocalEvent]
    private void OnLedgerStartup(Entity<KsRaidLedgerComponent> ledger, ref ComponentStartup args)
    {
        var ev = new KsRaidLedgerChangedEvent();
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnLedgerShutdown(Entity<KsRaidLedgerComponent> ledger, ref ComponentShutdown args)
    {
        var ev = new KsRaidLedgerChangedEvent();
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
