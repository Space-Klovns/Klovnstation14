using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.RoundEnd;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking.Components;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     Runs the extraction round: a raid map is made, opened for its duration, purged and deleted, again for each raid
///         the rule lists, and the round ends after the last (or, for a rule that does not end rounds, the rule does;
///         a repeating one never reaches the last). Other areas hear about each step through the events in
///         <c>KsRaidEvents.cs</c> and ask about the current raid through the lookups in
///         <c>KsExtractionRuleSystem.Lookups.cs</c>.
/// </summary>
public sealed partial class KsExtractionRuleSystem : GameRuleSystem<KsExtractionRuleComponent>
{
    [Dependency] private KsRaidGenerationSystem _generationSystem = default!;
    [Dependency] private KsRaidOwnershipSystem _ownershipSystem = default!;
    [Dependency] private RoundEndSystem _roundEndSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;

    /// <summary>
    ///     The last raid stamp handed out. The system lives as long as the server, rules come and go: stamps never repeat.
    /// </summary>
    private int _lastRaidStamp;

    protected override void Started(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (HasOtherActiveRule((uid, component)))
        {
            // The lookups and the ledger assume one rule; this one never ran, and leaves no ledger to read or tally.
            component.Refused = true;
            component.Phase = KsRaidPhase.Finished;
            var refusedEv = new KsRaidRuleRefusedEvent(uid);
            RaiseLocalEvent(ref refusedEv);
            _chatManager.SendAdminAlert(Loc.GetString("ks-extraction-admin-second-rule-refused"));
            ForceEndSelf(uid, gameRule);
            return;
        }

        component.BaseSeed = RobustRandom.Next();
        component.RaidIndex = 0;
        SetPhase((uid, component), KsRaidPhase.Intermission, Timing.CurTime + component.FirstRaidDelay);

        LoadHub((uid, component));

        // This rule's ledger is now the one to read.
        var ledgerOrderEv = new KsRaidLedgerOrderChangedEvent();
        RaiseLocalEvent(ref ledgerOrderEv);
    }

    protected override void Ended(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);

        // A refused rule never touched the pads or the raid of the rule that is running.
        if (component.Refused)
            return;

        _generationSystem.Cancel(uid);

        if (component.RaidMapUid != null)
            TearDownRaid((uid, component));

        SetPhase((uid, component), KsRaidPhase.Finished, component.PhaseEnd);

        // An ended rule's ledger stays, but no longer comes first.
        var ledgerOrderEv = new KsRaidLedgerOrderChangedEvent();
        RaiseLocalEvent(ref ledgerOrderEv);
    }

    protected override void ActiveTick(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        var rule = new Entity<KsExtractionRuleComponent>(uid, component);
        var now = Timing.CurTime;

        switch (component.Phase)
        {
            case KsRaidPhase.Intermission:
                TickIntermission(rule, now);
                break;
            case KsRaidPhase.Active:
                TickActive(rule, now);
                break;
            case KsRaidPhase.Collapsing:
                TickCollapsing(rule, now);
                break;
        }
    }

    /// <summary>
    ///     Makes the next raid once the wait is over, or ends the rule after the last.
    /// </summary>
    private void TickIntermission(Entity<KsExtractionRuleComponent> rule, TimeSpan now)
    {
        if (now < rule.Comp.PhaseEnd)
            return;

        if (HasRaidsLeft(rule))
            BeginGeneration(rule);
        else
            Finish(rule);
    }

    /// <summary>
    ///     Gives the warnings that have come due, and starts the purge once the raid's time is up.
    /// </summary>
    private void TickActive(Entity<KsExtractionRuleComponent> rule, TimeSpan now)
    {
        var component = rule.Comp;
        if (component.RaidMapUid is not { } activeMapUid)
            return;

        while (component.NextWarning < component.SortedWarnings.Count
               && component.PhaseEnd - now <= component.SortedWarnings[component.NextWarning])
        {
            var warningEv = new KsRaidWarningEvent(rule.Owner, activeMapUid, component.SortedWarnings[component.NextWarning]);
            component.NextWarning++;
            RaiseLocalEvent(ref warningEv);
        }

        if (now < component.PhaseEnd)
            return;

        component.NextPurgeDamage = now;
        SetPhase(rule, KsRaidPhase.Collapsing, now + component.CollapseGrace);

        var endingEv = new KsRaidEndingEvent(rule.Owner, activeMapUid, component.RaidIndex);
        RaiseLocalEvent(ref endingEv);
    }

    /// <summary>
    ///     Hurts whoever is still in the raid while the purge runs, then takes the raid down and moves on to the next.
    /// </summary>
    private void TickCollapsing(Entity<KsExtractionRuleComponent> rule, TimeSpan now)
    {
        var component = rule.Comp;
        while (component.NextPurgeDamage <= now && component.NextPurgeDamage < component.PhaseEnd)
        {
            ApplyPurgeDamage(rule);
            component.NextPurgeDamage += component.PurgeDamageInterval > TimeSpan.Zero
                ? component.PurgeDamageInterval
                : component.CollapseGrace;
        }

        if (now < component.PhaseEnd)
            return;

        TearDownRaid(rule);
        component.RaidsCompleted++;
        component.RaidIndex++;

        if (!HasRaidsLeft(rule))
        {
            Finish(rule);
            return;
        }

        SetPhase(rule, KsRaidPhase.Intermission, now + component.Intermission);
    }

    protected override void AppendRoundEndText(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);

        if (component.Refused)
            return;

        if (component.Repeat)
        {
            args.AddLine(Loc.GetString("ks-extraction-roundend-summary-endless",
                ("raids", component.RaidsCompleted),
                ("extractions", component.Extractions)));
            return;
        }

        args.AddLine(Loc.GetString("ks-extraction-roundend-summary",
            ("raids", component.RaidsCompleted),
            ("total", component.Raids.Count),
            ("extractions", component.Extractions)));
    }

    /// <param name="themeOverride">The theme to make the raid from; one of the raid's at random when unset.</param>
    /// <param name="seedOverride">The seed to make it from; the raid's own when unset.</param>
    private void BeginGeneration(
        Entity<KsExtractionRuleComponent> rule,
        ProtoId<KsRaidThemePrototype>? themeOverride = null,
        int? seedOverride = null)
    {
        var raid = GetRaidEntry(rule);
        var theme = themeOverride ?? RobustRandom.Pick(raid.Themes);

        // Generation tries seed, seed + 1, ...: a hash keeps one raid's tries from being the next raid's seed.
        var seed = seedOverride ?? raid.Seed ?? HashCode.Combine(rule.Comp.BaseSeed, rule.Comp.RaidIndex);

        SetPhase(rule, KsRaidPhase.Generating, rule.Comp.PhaseEnd);
        _generationSystem.Start(rule, theme, seed, rule.Comp.RaidIndex);
    }

    /// <summary>
    ///     A raid map was made, or not (<see cref="KsRaidGenerationFinishedEvent.MapUid"/> null).
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGenerationFinished(Entity<KsExtractionRuleComponent> rule, ref KsRaidGenerationFinishedEvent args)
    {
        var ruleUid = rule.Owner;
        var component = rule.Comp;
        var mapUid = args.MapUid;

        if (component.Phase != KsRaidPhase.Generating)
        {
            // The rule moved on while the map was being made.
            if (mapUid != null)
                QueueDel(mapUid);

            return;
        }

        var now = Timing.CurTime;

        if (mapUid is not { } raidMapUid)
        {
            _chatManager.SendAdminAlert(Loc.GetString("ks-extraction-admin-generation-failed", ("raid", component.RaidIndex + 1)));

            component.RaidIndex++;
            SetPhase((ruleUid, component), KsRaidPhase.Intermission, now + component.FailureRetryDelay);
            return;
        }

        var raid = GetRaidEntry((ruleUid, component));

        // Before the map is the rule's: whatever asks the rule about its map from here on reads this raid's stamp.
        component.RaidStamp = ++_lastRaidStamp;
        component.RaidMapUid = raidMapUid;
        _mapSystem.SetPaused(raidMapUid, false);

        component.SortedWarnings = new List<TimeSpan>(raid.Warnings);
        component.SortedWarnings.Sort((first, second) => second.CompareTo(first));

        SeekNextWarning((ruleUid, component), raid.Duration);

        SetPhase((ruleUid, component), KsRaidPhase.Active, now + raid.Duration);

        var startedEv = new KsRaidStartedEvent(ruleUid, raidMapUid, component.RaidIndex, component.RaidStamp, component.PhaseEnd, Warnings: component.SortedWarnings);
        RaiseLocalEvent(ref startedEv);
    }

    /// <summary>
    ///     Points <see cref="KsExtractionRuleComponent.NextWarning"/> at the first warning still ahead of
    ///         <paramref name="remaining"/>: those at or past it are not given.
    /// </summary>
    private static void SeekNextWarning(Entity<KsExtractionRuleComponent> rule, TimeSpan remaining)
    {
        rule.Comp.NextWarning = 0;
        while (rule.Comp.NextWarning < rule.Comp.SortedWarnings.Count
               && rule.Comp.SortedWarnings[rule.Comp.NextWarning] >= remaining)
        {
            rule.Comp.NextWarning++;
        }
    }

    /// <summary>
    ///     The raid the rule's index names: for a repeating rule the list starts over after its last entry.
    ///         Only for a rule that <see cref="HasRaidsLeft"/>.
    /// </summary>
    public KsRaidEntry GetRaidEntry(Entity<KsExtractionRuleComponent> rule)
    {
        var index = rule.Comp.Repeat ? rule.Comp.RaidIndex % rule.Comp.Raids.Count : rule.Comp.RaidIndex;
        return rule.Comp.Raids[index];
    }

    /// <summary>
    ///     Whether the rule has a raid to make next: always, if it repeats and lists any.
    /// </summary>
    public bool HasRaidsLeft(Entity<KsExtractionRuleComponent> rule)
    {
        return rule.Comp.Raids.Count > 0 && (rule.Comp.Repeat || rule.Comp.RaidIndex < rule.Comp.Raids.Count);
    }

    /// <summary>
    ///     Whether another extraction rule is running: the lookups, the pads and the ledger assume one rule.
    /// </summary>
    private bool HasOtherActiveRule(Entity<KsExtractionRuleComponent> rule)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out var otherUid, out _, out _, out _))
        {
            if (otherUid != rule.Owner)
                return true;
        }

        return false;
    }

    private void Finish(Entity<KsExtractionRuleComponent> rule)
    {
        if (!rule.Comp.EndsRound)
        {
            // Ending the rule makes it Finished; the round goes on.
            ForceEndSelf(rule.Owner);
            return;
        }

        SetPhase(rule, KsRaidPhase.Finished, rule.Comp.PhaseEnd);
        _roundEndSystem.EndRound(rule.Comp.RoundEndCountdown);
    }

    /// <summary>
    ///     Takes every player off the raid map and deletes it. Runs from <see cref="ActiveTick"/> or a rule ending,
    ///         never from an engine callback.
    /// </summary>
    private void TearDownRaid(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.RaidMapUid is not { } mapUid)
            return;

        var tearingDownEv = new KsRaidTearingDownEvent(rule.Owner, mapUid, rule.Comp.RaidIndex);
        RaiseLocalEvent(ref tearingDownEv);

        Evacuate(mapUid);

        var endedEv = new KsRaidEndedEvent(rule.Owner, mapUid, rule.Comp.RaidIndex);
        RaiseLocalEvent(ref endedEv);

        QueueDel(mapUid);
        rule.Comp.RaidMapUid = null;
    }

    /// <summary>
    ///     Moves the rule to a phase, or the end of its phase, and says so.
    /// </summary>
    private void SetPhase(Entity<KsExtractionRuleComponent> rule, KsRaidPhase phase, TimeSpan phaseEnd)
    {
        rule.Comp.Phase = phase;
        rule.Comp.PhaseEnd = phaseEnd;

        var ev = new KsRaidPhaseChangedEvent(rule.Owner, phase, phaseEnd, HasRaidsLeft(rule));
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        if (RuleQuery.TryComp(args.RuleUid, out var component))
            component.Extractions++;
    }
}
