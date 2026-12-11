using Content.Server._KS14.Extraction.Events;

namespace Content.Server._KS14.Extraction.Response;

public sealed partial class KsRaidOverrideSystem
{
    /// <summary>
    ///     The crew switch the plant's switches back on, if they are to (<see cref="KsRaidOverrideComponent.RestorePower"/>),
    ///         there are crew, the override is not over and the bus is dead. Only the switches: sabotage keeps the bus
    ///         dead, and then nothing is announced; the override starts when a contractor mends it
    ///         (<see cref="KsRaidPowerChangedEvent"/>).
    /// </summary>
    private void TryRestorePower(Entity<KsRaidOverrideStateComponent> map)
    {
        var stateComponent = map.Comp;
        stateComponent.RestoreAt = null;
        if (!_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !overrideComponent.RestorePower
            || stateComponent.Stage == KsRaidOverrideStage.Done
            || stateComponent.Crew.Count == 0
            || _raidPowerSystem.IsPowered(map.Owner))
            return;

        stateComponent.RestoreRequested = _raidPowerSystem.TrySwitchPower(map.Owner, on: true);
    }

    /// <summary>
    ///     The power went down while the crew hold the console: they switch it back on after
    ///         <see cref="KsRaidOverrideComponent.RestoreDelay"/>. Not for the raid opening, and not with no crew yet
    ///         (they restore on arriving).
    /// </summary>
    private void ScheduleRestorePower(Entity<KsRaidOverrideStateComponent> map, KsRaidPowerChangeCause cause)
    {
        var stateComponent = map.Comp;
        if (cause == KsRaidPowerChangeCause.Opening
            || stateComponent.Crew.Count == 0
            || stateComponent.Stage == KsRaidOverrideStage.Done
            || !_overrideQuery.TryComp(stateComponent.RuleUid, out var overrideComponent)
            || !overrideComponent.RestorePower)
            return;

        stateComponent.RestoreAt = _gameTiming.CurTime + overrideComponent.RestoreDelay;
    }
}
