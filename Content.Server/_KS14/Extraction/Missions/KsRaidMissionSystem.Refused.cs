using Content.Server._KS14.Extraction.Events;

namespace Content.Server._KS14.Extraction.Missions;

public sealed partial class KsRaidMissionSystem
{
    /// <summary>
    ///     A refused rule never ran, and leaves no mission ledger to read.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRuleRefused(ref KsRaidRuleRefusedEvent args)
    {
        RemComp<KsRaidMissionLedgerComponent>(args.RuleUid);
    }
}
