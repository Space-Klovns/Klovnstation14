using Content.Server._KS14.Extraction.Events;

namespace Content.Server._KS14.Extraction.Scoring;

public sealed partial class KsRaidScoringSystem
{
    /// <summary>
    ///     A refused rule never ran, and leaves no ledger to read or tally.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRuleRefused(ref KsRaidRuleRefusedEvent args)
    {
        RemComp<KsRaidLedgerComponent>(args.RuleUid);
    }
}
