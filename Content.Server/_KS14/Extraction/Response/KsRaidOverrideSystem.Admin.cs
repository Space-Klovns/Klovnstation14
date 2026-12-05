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
    ///     Runs the override now, as an admin: no wind-up, and the crew's death does not stop it. False without a console, with
    ///         one already running, or with too little time left.
    /// </summary>
    public bool TryForceRun(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent)
            || stateComponent.Stage == KsRaidOverrideStage.Running
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent)
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent)
            || !HasTimeToGain(ruleComponent, overrideComponent, TimeSpan.Zero))
            return false;

        stateComponent.Forced = true;
        Run((raidMapUid, stateComponent), (stateComponent.RuleUid, ruleComponent), overrideComponent, (consoleUid, consoleComponent));
        return stateComponent.Stage == KsRaidOverrideStage.Running;
    }

    /// <summary>
    ///     Stops the winding up or running override, as an admin. False if there is none.
    /// </summary>
    public bool TryAbort(EntityUid raidMapUid)
    {
        return _stateQuery.TryComp(raidMapUid, out var stateComponent) && Abort((raidMapUid, stateComponent), AbortReason.Stopped);
    }

    public KsRaidOverrideStage GetStage(EntityUid raidMapUid)
    {
        return _stateQuery.TryComp(raidMapUid, out var stateComponent) ? stateComponent.Stage : KsRaidOverrideStage.Done;
    }

    /// <summary>
    ///     What the override is doing, for the admin command. Null if the raid map has none.
    /// </summary>
    public KsRaidOverrideStatus? GetStatus(EntityUid raidMapUid)
    {
        if (!_stateQuery.TryComp(raidMapUid, out var stateComponent))
            return null;

        var now = _gameTiming.CurTime;
        TimeSpan? remaining = null;
        if (_ruleQuery.TryComp(stateComponent.RuleUid, out var ruleComponent) && ruleComponent.Phase == KsRaidPhase.Active)
            remaining = ruleComponent.PhaseEnd - now;

        return new KsRaidOverrideStatus(
            stateComponent.Stage,
            stateComponent.Stage == KsRaidOverrideStage.WindingUp ? stateComponent.WindUpEnd - now : null,
            stateComponent.Crew.Count,
            stateComponent.OriginalEnd is { } original ? original - now : null,
            remaining,
            stateComponent.ConsoleUid != null);
    }
}
