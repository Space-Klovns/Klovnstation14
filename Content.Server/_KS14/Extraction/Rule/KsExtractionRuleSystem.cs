using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.Chat.Managers;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules;
using Content.Server.RoundEnd;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     Runs the extraction round: a raid map is made, opened for its duration, purged and deleted, again for each raid
///         the rule lists, and the round ends after the last. Other areas hear about each step through the events in
///         <c>KsRaidEvents.cs</c> and ask about the current raid through the lookups at the end of this class.
/// </summary>
public sealed partial class KsExtractionRuleSystem : GameRuleSystem<KsExtractionRuleComponent>
{
    [Dependency] private KsRaidGenerationSystem _generationSystem = default!;
    [Dependency] private KsRaidOwnershipSystem _ownershipSystem = default!;
    [Dependency] private RoundEndSystem _roundEndSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private IChatManager _chatManager = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;

    protected override void Started(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        component.BaseSeed = RobustRandom.Next();
        component.RaidIndex = 0;
        SetPhase((uid, component), KsRaidPhase.Intermission, Timing.CurTime + component.FirstRaidDelay);
    }

    protected override void Ended(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);

        _generationSystem.Cancel(uid);

        if (component.RaidMapUid != null)
            TearDownRaid((uid, component));

        SetPhase((uid, component), KsRaidPhase.Finished, component.PhaseEnd);
    }

    protected override void ActiveTick(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        var rule = new Entity<KsExtractionRuleComponent>(uid, component);
        var now = Timing.CurTime;

        switch (component.Phase)
        {
            case KsRaidPhase.Intermission:
                if (now < component.PhaseEnd)
                    break;

                if (component.RaidIndex >= component.Raids.Count)
                    Finish(rule);
                else
                    BeginGeneration(rule);

                break;
            case KsRaidPhase.Active:
                if (component.RaidMapUid is not { } activeMapUid)
                    break;

                while (component.NextWarning < component.SortedWarnings.Count
                       && component.PhaseEnd - now <= component.SortedWarnings[component.NextWarning])
                {
                    var warningEv = new KsRaidWarningEvent(uid, activeMapUid, component.SortedWarnings[component.NextWarning]);
                    component.NextWarning++;
                    RaiseLocalEvent(ref warningEv);
                }

                if (now < component.PhaseEnd)
                    break;

                component.NextPurgeDamage = now;
                SetPhase(rule, KsRaidPhase.Collapsing, now + component.CollapseGrace);

                var endingEv = new KsRaidEndingEvent(uid, activeMapUid, component.RaidIndex);
                RaiseLocalEvent(ref endingEv);
                break;
            case KsRaidPhase.Collapsing:
                while (component.NextPurgeDamage <= now && component.NextPurgeDamage < component.PhaseEnd)
                {
                    ApplyPurgeDamage(rule);
                    component.NextPurgeDamage += component.PurgeDamageInterval > TimeSpan.Zero
                        ? component.PurgeDamageInterval
                        : component.CollapseGrace;
                }

                if (now < component.PhaseEnd)
                    break;

                TearDownRaid(rule);
                component.RaidsCompleted++;
                component.RaidIndex++;

                if (component.RaidIndex >= component.Raids.Count)
                {
                    Finish(rule);
                    break;
                }

                SetPhase(rule, KsRaidPhase.Intermission, now + component.Intermission);
                break;
        }
    }

    protected override void AppendRoundEndText(EntityUid uid, KsExtractionRuleComponent component, GameRuleComponent gameRule, ref RoundEndTextAppendEvent args)
    {
        base.AppendRoundEndText(uid, component, gameRule, ref args);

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
        var raid = rule.Comp.Raids[rule.Comp.RaidIndex];
        var theme = themeOverride ?? RobustRandom.Pick(raid.Themes);

        // Generation tries seed, seed + 1, ...: a hash keeps one raid's tries from being the next raid's seed.
        var seed = seedOverride ?? raid.Seed ?? HashCode.Combine(rule.Comp.BaseSeed, rule.Comp.RaidIndex);

        SetPhase(rule, KsRaidPhase.Generating, rule.Comp.PhaseEnd);
        _generationSystem.Start(rule, theme, seed, rule.Comp.RaidIndex);
    }

    /// <summary>
    ///     Called by <see cref="KsRaidGenerationSystem"/> when a raid map is made, or null when it could not be.
    /// </summary>
    public void OnGenerationFinished(EntityUid ruleUid, EntityUid? mapUid)
    {
        if (!RuleQuery.TryComp(ruleUid, out var component))
        {
            if (mapUid != null)
                QueueDel(mapUid);

            return;
        }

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
            SetPhase((ruleUid, component), KsRaidPhase.Intermission, now);
            return;
        }

        var raid = component.Raids[component.RaidIndex];

        component.RaidMapUid = raidMapUid;
        _mapSystem.SetPaused(raidMapUid, false);

        component.SortedWarnings = new List<TimeSpan>(raid.Warnings);
        component.SortedWarnings.Sort((first, second) => second.CompareTo(first));

        component.NextWarning = 0;
        while (component.NextWarning < component.SortedWarnings.Count && component.SortedWarnings[component.NextWarning] >= raid.Duration)
        {
            component.NextWarning++;
        }

        SetPhase((ruleUid, component), KsRaidPhase.Active, now + raid.Duration);

        var startedEv = new KsRaidStartedEvent(ruleUid, raidMapUid, component.RaidIndex, component.PhaseEnd, Warnings: component.SortedWarnings);
        RaiseLocalEvent(ref startedEv);
    }

    private void Finish(Entity<KsExtractionRuleComponent> rule)
    {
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

        var ev = new KsRaidPhaseChangedEvent(rule.Owner, phase, phaseEnd, rule.Comp.RaidIndex < rule.Comp.Raids.Count);
        RaiseLocalEvent(ref ev);
    }

    [SubscribeLocalEvent]
    private void OnExtracted(ref KsRaidExtractedEvent args)
    {
        if (RuleQuery.TryComp(args.RuleUid, out var component))
            component.Extractions++;
    }

    // Class event: broadcast, by value.
    [SubscribeLocalEvent]
    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        var query = QueryActiveRules();
        if (!query.MoveNext(out _, out _, out _, out _))
            return;

        // Every body a player is given in an extraction round is theirs alone; see the ownership system.
        _ownershipSystem.SetOwner(args.Mob, args.Player.UserId);
    }

    /// <summary>
    ///     The raid map the entity is standing on.
    /// </summary>
    public bool TryGetRaidMap(EntityUid uid, [NotNullWhen(true)] out Entity<KsRaidMapComponent>? raidMap)
    {
        raidMap = null;

        if (Transform(uid).MapUid is not { } mapUid || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent))
            return false;

        raidMap = (mapUid, raidMapComponent);
        return true;
    }

    /// <summary>
    ///     Whether the map is the open raid of a rule.
    /// </summary>
    public bool IsActiveRaidMap(EntityUid mapUid)
    {
        return TryGetRule(mapUid, out var rule)
               && rule.Comp.Phase == KsRaidPhase.Active
               && rule.Comp.RaidMapUid == mapUid;
    }

    /// <summary>
    ///     The extraction rule running this round, whatever phase it is in.
    /// </summary>
    public bool TryGetActiveRule(out Entity<KsExtractionRuleComponent> rule)
    {
        var query = QueryActiveRules();
        while (query.MoveNext(out var ruleUid, out _, out var component, out _))
        {
            rule = (ruleUid, component);
            return true;
        }

        rule = default;
        return false;
    }

    /// <summary>
    ///     The raid that is open right now, with its rule.
    /// </summary>
    public bool TryGetActiveRaid(out Entity<KsExtractionRuleComponent> rule, out Entity<KsRaidMapComponent> raidMap)
    {
        var query = EntityQueryEnumerator<KsExtractionRuleComponent>();
        while (query.MoveNext(out var ruleUid, out var component))
        {
            if (component.Phase != KsRaidPhase.Active
                || component.RaidMapUid is not { } mapUid
                || !_raidMapQuery.TryComp(mapUid, out var raidMapComponent))
                continue;

            rule = (ruleUid, component);
            raidMap = (mapUid, raidMapComponent);
            return true;
        }

        rule = default;
        raidMap = default;
        return false;
    }

    /// <summary>
    ///     The rule that made the raid map.
    /// </summary>
    public bool TryGetRule(EntityUid raidMapUid, out Entity<KsExtractionRuleComponent> rule)
    {
        rule = default;

        if (!_raidMapQuery.TryComp(raidMapUid, out var raidMap)
            || !RuleQuery.TryComp(raidMap.RuleUid, out var component))
            return false;

        rule = (raidMap.RuleUid, component);
        return true;
    }

    /// <summary>
    ///     Active: time left in the raid. Collapsing: zero. Otherwise null.
    /// </summary>
    public TimeSpan? GetTimeRemaining(Entity<KsExtractionRuleComponent?> rule)
    {
        if (!RuleQuery.Resolve(ref rule, logMissing: false) || rule.Comp is not { } component)
            return null;

        return component.Phase switch
        {
            KsRaidPhase.Active => component.PhaseEnd - Timing.CurTime,
            KsRaidPhase.Collapsing => TimeSpan.Zero,
            _ => null,
        };
    }

    /// <summary>
    ///     Intermission: time until the next raid is made. Null while one is being made, or when there is no next.
    /// </summary>
    public TimeSpan? GetTimeUntilNextRaid(Entity<KsExtractionRuleComponent?> rule)
    {
        if (!RuleQuery.Resolve(ref rule, logMissing: false)
            || rule.Comp is not { Phase: KsRaidPhase.Intermission } component)
            return null;

        return component.PhaseEnd - Timing.CurTime;
    }

    /// <summary>
    ///     Active: ends the raid now. For tests and admins.
    /// </summary>
    public void ForceEndRaid(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Active)
            SetPhase(rule, KsRaidPhase.Active, Timing.CurTime);
    }

    /// <summary>
    ///     Intermission: starts the next raid now. For tests and admins.
    /// </summary>
    public void SkipIntermission(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.Phase == KsRaidPhase.Intermission)
            SetPhase(rule, KsRaidPhase.Intermission, Timing.CurTime);
    }
}
