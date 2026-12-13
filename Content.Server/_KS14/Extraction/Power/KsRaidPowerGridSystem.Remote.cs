using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Power;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Power;

// Remote switching and the per-district power event.
public sealed partial class KsRaidPowerGridSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsPowerSwitchSystem _powerSwitchSystem = default!;
    [Dependency] private ApcSystem _apcSystem = default!;
    [Dependency] private EntityQuery<KsPowerSwitchComponent> _switchQuery = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;

    /// <summary>
    ///     Called by <see cref="KsRaidPowerSystem.TrySwitchPower"/> before it works the generator. Marks every district
    ///         the switch will bring to <paramref name="on"/> (<paramref name="generatorMoves"/>: the generator's switch
    ///         is the one moving) so the change reads as remote. On, it also closes every strip's relay and APC breaker,
    ///         whoever opened them; a cut cable or a destroyed machine stays as it is. The change counts as remote for
    ///         <paramref name="window"/> (<see cref="KsRaidRemoteSwitch"/>).
    /// </summary>
    public void SwitchStrips(Entity<KsRaidPowerGridComponent?> raidMap, bool on, bool generatorMoves, TimeSpan window)
    {
        if (!_gridQuery.Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false))
            return;

        foreach (var strip in raidMap.Comp.Strips.Values)
        {
            var closes = on && CloseStrip(strip);
            if (_powerBusSystem.IsLive(raidMap.Owner, strip.Channel) == on || !(generatorMoves || closes))
                continue;

            raidMap.Comp.RemoteSwitch[strip.District] = on;
            raidMap.Comp.RemoteSwitchEnd[strip.District] = _gameTiming.CurTime + window;
        }
    }

    /// <summary>
    ///     Closes the strip's relay switch and APC breaker. True if either was open.
    /// </summary>
    private bool CloseStrip(KsRaidStrip strip)
    {
        var moved = false;
        if (!TerminatingOrDeleted(strip.Relay) && _switchQuery.TryComp(strip.Relay, out var relaySwitch) && !relaySwitch.On)
        {
            _powerSwitchSystem.SetOn(strip.Relay, true);
            moved = true;
        }

        if (!TerminatingOrDeleted(strip.Apc))
            moved |= _apcSystem.SetMainBreaker(strip.Apc, true);

        return moved;
    }

    private bool IsRemoteSwitch(KsRaidPowerGridComponent gridComponent, int district, bool live)
    {
        return gridComponent.RemoteSwitch.TryGetValue(district, out var switchedTo)
            && gridComponent.RemoteSwitchEnd.TryGetValue(district, out var end)
            && KsRaidRemoteSwitch.Counts(switchedTo, end, live, _gameTiming.CurTime);
    }

    [SubscribeLocalEvent]
    private void OnPowerBusChanged(ref KsPowerBusChangedEvent args)
    {
        if (!_gridQuery.TryComp(args.MapUid, out var gridComponent) || !_raidMapQuery.TryComp(args.MapUid, out var raidMapComponent))
            return;

        foreach (var strip in gridComponent.Strips.Values)
        {
            if (strip.Channel != args.Channel)
                continue;

            var cause = KsRaidPowerChangeCause.Plant;
            if (!gridComponent.LiveBefore.Contains(strip.District))
                cause = KsRaidPowerChangeCause.Opening;
            else if (IsRemoteSwitch(gridComponent, strip.District, args.Live))
                cause = KsRaidPowerChangeCause.Remote;

            if (args.Live)
                gridComponent.LiveBefore.Add(strip.District);

            gridComponent.RemoteSwitch.Remove(strip.District);
            gridComponent.RemoteSwitchEnd.Remove(strip.District);

            var ev = new KsRaidDistrictPowerChangedEvent(raidMapComponent.RuleUid, args.MapUid, strip.District, args.Live, cause);
            RaiseLocalEvent(ref ev);
        }
    }
}
