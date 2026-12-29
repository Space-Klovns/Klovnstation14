using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Home;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     The Redacted's early purge. At a raid's start a console is put in the core (<see cref="KsRaidResonatorControlComponent"/>).
///         The squads that reach the core (<see cref="KsRaidResponseArrivedEvent"/>) are its crew: each one's post becomes the tile
///         in front of it, so the squad's own walk-home brings it back to work there. Once the plant has power the crew wind
///         the override up for <see cref="KsRaidOverrideComponent.WindUp"/>, and if one of them is at the console when it
///         completes, the rule's end is cut to <see cref="KsRaidOverrideComponent.Countdown"/>
///         (<see cref="KsExtractionRuleSystem.TrySetTimeRemaining"/>: the purge clock, the lead-up and the watches follow the end
///         time by themselves).
/// </summary>
/// <remarks>
///     Everything that stops it is an event: the crew's deaths and removal, the plant's power going down
///         (<see cref="KsRaidPowerChangedEvent"/>), a contractor working the console, an admin. Stopping puts the end time back
///         as it was. Only two things are on a clock, the wind-up's end and the crew's scheduled switch-on: two
///         comparisons a tick on the raid map's state. While it winds up or runs, the crew's distance from the console is
///         read each tick too, as nothing reports the crew walking (<see cref="UpdateDefended"/>).
/// </remarks>
public sealed partial class KsRaidOverrideSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidPowerSystem _raidPowerSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private KsRaidAnnouncementSystem _raidAnnouncementSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private KsSharedRaidResonatorControlSystem _consoleSystem = default!;
    [Dependency] private EntityQuery<KsRaidOverrideComponent> _overrideQuery = default!;
    [Dependency] private EntityQuery<KsRaidOverrideStateComponent> _stateQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsExtractionRuleComponent> _ruleQuery = default!;
    [Dependency] private EntityQuery<KsRaidResonatorControlComponent> _consoleQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    private static readonly LocId RequestMessage = "ks-extraction-announce-override-request";
    private static readonly LocId RunningMessage = "ks-extraction-announce-override-running";
    private static readonly LocId LiftedMessage = "ks-extraction-announce-override-lifted";
    private static readonly LocId PowerRestoredMessage = "ks-extraction-announce-power-restored-remote";

    /// <summary>
    ///     What stopped the override: it decides what the console is left as and whether the crew can start again.
    /// </summary>
    private enum AbortReason : byte
    {
        /// <summary>
        ///     A contractor at the console, an admin, or the plant's power.
        /// </summary>
        Stopped,

        /// <summary>
        ///     The crew are dead; a squad that arrives later can start it again.
        /// </summary>
        CrewLost,
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsRaidOverrideStateComponent>();
        while (query.MoveNext(out var mapUid, out var stateComponent))
        {
            if (stateComponent.Stage == KsRaidOverrideStage.WindingUp && now >= stateComponent.WindUpEnd)
                CompleteWindUp((mapUid, stateComponent));

            if (stateComponent.RestoreAt is { } restoreAt && now >= restoreAt)
                TryRestorePower((mapUid, stateComponent));

            UpdateDefended(stateComponent);
        }
    }

    /// <summary>
    ///     While the override winds up or runs, whether any of the crew stands within
    ///         <see cref="KsRaidOverrideComponent.DefenseRange"/> of the console, networked on it so a contractor's client
    ///         refuses them as the server does. Read each tick: nothing raises an event as the crew walk, and they are a
    ///         squad or two, on one raid map at a time.
    /// </summary>
    private void UpdateDefended(KsRaidOverrideStateComponent stateComponent)
    {
        if (stateComponent.Stage is not (KsRaidOverrideStage.WindingUp or KsRaidOverrideStage.Running)
            || stateComponent.ConsoleUid is not { } consoleUid
            || !_consoleQuery.TryComp(consoleUid, out var consoleComponent)
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent))
            return;

        _consoleSystem.SetDefended((consoleUid, consoleComponent), HasCrewWithin(stateComponent, consoleUid, overrideComponent.DefenseRange));
    }

    private bool TryGetMap(EntityUid consoleUid, out Entity<KsRaidOverrideStateComponent> map)
    {
        map = default;
        if (Transform(consoleUid).MapUid is not { } mapUid || !_stateQuery.TryComp(mapUid, out var stateComponent))
            return false;

        map = (mapUid, stateComponent);
        return true;
    }

    /// <summary>
    ///     The only way the stage changes, so what the raid's players are shown of it can't fall behind.
    /// </summary>
    private void SetStage(Entity<KsRaidOverrideStateComponent> map, KsRaidOverrideStage stage)
    {
        map.Comp.Stage = stage;
        _consoleSystem.SetNotice(map.Owner, stage switch
        {
            KsRaidOverrideStage.WindingUp => KsRaidResonatorControlStage.WindingUp,
            KsRaidOverrideStage.Running => KsRaidResonatorControlStage.Running,
            _ => KsRaidResonatorControlStage.Idle,
        });
    }

    private void RaiseChanged(Entity<KsRaidOverrideStateComponent> map, KsExtractionRuleComponent ruleComponent)
    {
        var ev = new KsRaidOverrideChangedEvent(map.Comp.RuleUid, map.Owner, map.Comp.Stage, ruleComponent.PhaseEnd);
        RaiseLocalEvent(ref ev);
    }

    private static KsPopupMessage MinutesAndSeconds(LocId id, TimeSpan time)
    {
        var (minutes, seconds) = KsRaidTime.SplitTime(time);
        return KsPopupMessage.Create(id, ("minutes", minutes), ("seconds", seconds));
    }
}
