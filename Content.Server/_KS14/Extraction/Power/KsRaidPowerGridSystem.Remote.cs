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
    ///     How long the plant's own remote switch of <paramref name="raidMapUid"/> counts, or null for a map without a grid.
    /// </summary>
    public TimeSpan? GetRemoteSwitchWindow(EntityUid raidMapUid)
    {
        return _gridQuery.TryComp(raidMapUid, out var gridComponent) ? gridComponent.RemoteSwitchWindow : null;
    }

    /// <summary>
    ///     Called by <see cref="KsRaidPowerSystem.TrySwitchPower"/> before it works the generator. Marks every district
    ///         the switch will bring to <paramref name="on"/> (<paramref name="generatorMoves"/>: the generator's switch
    ///         is the one moving) so the change reads as remote. On, it also closes every strip's relay and APC breaker,
    ///         whoever opened them; a cut cable or a destroyed machine stays as it is.
    /// </summary>
    public void SwitchStrips(Entity<KsRaidPowerGridComponent?> raidMap, bool on, bool generatorMoves)
    {
        if (!_gridQuery.Resolve(raidMap.Owner, ref raidMap.Comp, logMissing: false))
            return;

        foreach (var strip in raidMap.Comp.Strips.Values)
        {
            var closes = on && CloseStrip(strip);
            if (_powerBusSystem.IsLive(raidMap.Owner, strip.Channel) == on || !(generatorMoves || closes))
                continue;

            raidMap.Comp.RemoteSwitch[strip.District] = on;
            raidMap.Comp.RemoteSwitchEnd[strip.District] = _gameTiming.CurTime + raidMap.Comp.RemoteSwitchWindow;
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
            else if (gridComponent.RemoteSwitch.TryGetValue(strip.District, out var switchedTo) && switchedTo == args.Live
                && gridComponent.RemoteSwitchEnd.TryGetValue(strip.District, out var end) && _gameTiming.CurTime <= end)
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
