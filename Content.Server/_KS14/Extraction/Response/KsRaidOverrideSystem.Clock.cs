using System.Numerics;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidOverrideSystem
{
    /// <summary>
    ///     The crew start winding the override up, if there are crew, the plant has power, and the raid has time enough for
    ///         the override to be worth it. With too little time it is given up for good.
    /// </summary>
    private void TryBeginWindUp(Entity<KsRaidOverrideStateComponent> map, KsRaidOverrideComponent overrideComponent)
    {
        var stateComponent = map.Comp;
        if (stateComponent.Stage is not (KsRaidOverrideStage.Idle or KsRaidOverrideStage.Aborted)
            || stateComponent.Crew.Count == 0
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent))
            return;

        if (!HasTimeToGain(ruleComponent, overrideComponent, overrideComponent.WindUp))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        if (!_raidPowerSystem.IsPowered(map.Owner))
            return;

        stateComponent.Stage = KsRaidOverrideStage.WindingUp;
        stateComponent.WindUpEnd = _gameTiming.CurTime + overrideComponent.WindUp;
        _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.WindingUp, stateComponent.WindUpEnd);
        _raidAnnouncementSystem.Announce(map.Owner, KsPopupMessage.Create(RequestMessage));
        RaiseChanged(map, ruleComponent);
    }

    private bool HasTimeToGain(KsExtractionRuleComponent ruleComponent, KsRaidOverrideComponent overrideComponent, TimeSpan spent)
    {
        return ruleComponent.Phase == KsRaidPhase.Active
            && ruleComponent.PhaseEnd - _gameTiming.CurTime - spent >= overrideComponent.Countdown + overrideComponent.MinGain;
    }

    /// <summary>
    ///     The wind-up is up: it runs if one of the crew is at the console and the raid still has the time. If none is, they
    ///         were drawn off, and it starts over.
    /// </summary>
    private void CompleteWindUp(Entity<KsRaidOverrideStateComponent> map)
    {
        var stateComponent = map.Comp;
        if (!_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent)
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        if (!HasTimeToGain(ruleComponent, overrideComponent, TimeSpan.Zero))
        {
            stateComponent.Stage = KsRaidOverrideStage.Done;
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.Idle);
            RaiseChanged(map, ruleComponent);
            return;
        }

        if (!HasCrewWithin(stateComponent, consoleUid, overrideComponent.WorkRange))
        {
            stateComponent.WindUpEnd = _gameTiming.CurTime + overrideComponent.WindUp;
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.WindingUp, stateComponent.WindUpEnd);
            return;
        }

        Run(map, (stateComponent.RuleUid, ruleComponent), overrideComponent, (consoleUid, consoleComponent));
    }

    /// <summary>
    ///     Cuts the raid's end to the countdown, keeping the end it had.
    /// </summary>
    private void Run(
        Entity<KsRaidOverrideStateComponent> map,
        Entity<KsExtractionRuleComponent> rule,
        KsRaidOverrideComponent overrideComponent,
        Entity<KsRaidResonatorControlComponent> console)
    {
        var stateComponent = map.Comp;
        stateComponent.OriginalEnd = rule.Comp.PhaseEnd;
        if (!_ruleSystem.TrySetTimeRemaining(rule, overrideComponent.Countdown))
        {
            stateComponent.OriginalEnd = null;
            stateComponent.Stage = KsRaidOverrideStage.Done;
            return;
        }

        stateComponent.Stage = KsRaidOverrideStage.Running;
        _consoleSystem.SetStage(console, KsRaidResonatorControlStage.Running, rule.Comp.PhaseEnd);
        _raidAnnouncementSystem.Announce(map.Owner, MinutesAndSeconds(RunningMessage, overrideComponent.Countdown));
        RaiseChanged(map, rule.Comp);
    }

    /// <summary>
    ///     Stops the winding up or the running override and puts the end time back as it was, unless it has gone past
    ///         meanwhile or someone moved it later. The console goes quiet, and the raid says so.
    /// </summary>
    private bool Abort(Entity<KsRaidOverrideStateComponent> map, AbortReason reason)
    {
        var stateComponent = map.Comp;
        if (stateComponent.Stage is not (KsRaidOverrideStage.WindingUp or KsRaidOverrideStage.Running)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent))
            return false;

        var now = _gameTiming.CurTime;
        if (stateComponent.OriginalEnd is { } originalEnd && originalEnd > now && originalEnd > ruleComponent.PhaseEnd)
            _ruleSystem.TrySetTimeRemaining((stateComponent.RuleUid, ruleComponent), originalEnd - now);

        stateComponent.OriginalEnd = null;
        stateComponent.Forced = false;
        stateComponent.Stage = reason == AbortReason.CrewLost ? KsRaidOverrideStage.Idle : KsRaidOverrideStage.Aborted;

        if (stateComponent.ConsoleUid is { } consoleUid && _consoleQuery.TryComp(consoleUid, out var consoleComponent))
            _consoleSystem.SetStage((consoleUid, consoleComponent), KsRaidResonatorControlStage.Idle);

        var remaining = ruleComponent.Phase == KsRaidPhase.Active ? ruleComponent.PhaseEnd - now : TimeSpan.Zero;
        _raidAnnouncementSystem.Announce(map.Owner, MinutesAndSeconds(LiftedMessage, remaining));
        RaiseChanged(map, ruleComponent);
        return true;
    }

    /// <summary>
    ///     The plant going down stops it, and the crew will switch it back on after a while; coming back up starts the
    ///         crew from the beginning, and says so if the crew's own switch did it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            return;

        var map = (args.RaidMapUid, stateComponent);
        var restoredByCrew = stateComponent.RestoreRequested && args.Cause == KsRaidPowerChangeCause.Remote;
        stateComponent.RestoreRequested = false;
        stateComponent.RestoreAt = null;

        if (!args.Powered)
        {
            Abort(map, AbortReason.Stopped);
            ScheduleRestorePower(map, args.Cause);
            return;
        }

        if (restoredByCrew && !stateComponent.PowerRestored)
        {
            stateComponent.PowerRestored = true;
            _raidAnnouncementSystem.Announce(args.RaidMapUid, KsPopupMessage.Create(PowerRestoredMessage));
        }

        if (_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent))
            TryBeginWindUp(map, overrideComponent);
    }

    /// <summary>
    ///     The purge is here: nothing left to stop.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        if (!_stateQuery.TryComp(args.RaidMapUid, out var stateComponent))
            return;

        stateComponent.Stage = KsRaidOverrideStage.Done;
        stateComponent.OriginalEnd = null;
    }
}
