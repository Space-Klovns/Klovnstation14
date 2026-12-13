using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Void;
using Content.Server.Radiation.Components;
using Content.Server.Radiation.Events;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     The chronometer's buzzing: at each warning the raid lists, when the purge begins, now and then on the raid
///         map, and a stutter when a response force is set off or the raid's power changes. Each goes to the one
///         holding the watch (in a hand or a slot, not in a bag) and nobody else, as a sound and a popup; in raw
///         bluespace it crackles in place of all of them. It also ticks, like a Geiger counter, at a rate that follows the
///         radiation the holder takes (a hot room), read from the holder's receiver at each radiation update. The popups
///         are deferred, so they follow the holder's language.
///     The warnings and the routine buzz are the holder's client's to sound, on its own clock from what this networks
///         (the end time, the warnings, when the buzz is due, the raid map): the server keeps that schedule and sends
///         only their popups, which the client matches to its own. The purge, the stutters and the ticking come from
///         what only the server knows, so the server sounds them.
/// </summary>
public sealed partial class KsRaidWatchSystem : KsSharedRaidWatchSystem
{
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidDecoherenceSystem _decoherenceSystem = default!;
    [Dependency] private EntityQuery<KsRaidWatchHeldComponent> _heldQuery = default!;
    [Dependency] private EntityQuery<RadiationReceiverComponent> _receiverQuery = default!;

    private static readonly LocId PurgePopupMessage = "ks-extraction-watch-purge";
    private static readonly LocId ResponseMessage = "ks-extraction-watch-response";
    private static readonly LocId PowerMessage = "ks-extraction-watch-power";
    private static readonly LocId OverrideMessage = "ks-extraction-watch-override";

    /// <summary>
    ///     A watch made while a raid is open starts from where the raid is now.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidWatchComponent> entity, ref MapInitEvent args)
    {
        // Made, or loaded, already held: no container message comes for that.
        UpdateHolder(entity);

        if (!_ruleSystem.TryGetActiveRaid(out var rule, out var raidMap))
            return;

        SetRaidState(entity, KsRaidWatchPhase.Active, rule.Comp.PhaseEnd);
        SetSchedule(entity, rule.Comp.SortedWarnings, raidMap.Owner);
        SetNextBuzz(entity, _timing.CurTime + entity.Comp.BuzzInterval);
    }

    [SubscribeLocalEvent]
    private void OnRaidPhaseChanged(ref KsRaidPhaseChangedEvent args)
    {
        var phase = args.Phase switch
        {
            KsRaidPhase.Active => KsRaidWatchPhase.Active,
            KsRaidPhase.Collapsing => KsRaidWatchPhase.Purging,
            _ => KsRaidWatchPhase.Idle,
        };

        // A handful of watches, once a phase.
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            SetRaidState((watchUid, watchComponent), phase, phase == KsRaidWatchPhase.Active ? args.PhaseEnd : TimeSpan.Zero);

            // The warnings come with the raid's start; outside an open raid there are none.
            if (phase != KsRaidWatchPhase.Active && watchComponent.Warnings.Count > 0)
                SetSchedule((watchUid, watchComponent), new List<TimeSpan>(), watchComponent.RaidMapUid);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidStarted(ref KsRaidStartedEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            SetSchedule((watchUid, watchComponent), args.Warnings ?? new List<TimeSpan>(), args.RaidMapUid);
            SetNextBuzz((watchUid, watchComponent), _timing.CurTime + watchComponent.BuzzInterval);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidWarning(ref KsRaidWarningEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            if (TryGetHolder(watchUid, out var holderUid))
                Buzz((watchUid, watchComponent), holderUid, args.Remaining);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidEnding(ref KsRaidEndingEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            if (TryGetHolder(watchUid, out var holderUid))
                Notify((watchUid, watchComponent), holderUid, watchComponent.PurgeSound, KsPopupMessage.Create(PurgePopupMessage), PopupType.LargeCaution);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidEnded(ref KsRaidEndedEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            SetSchedule((watchUid, watchComponent), watchComponent.Warnings, raidMapUid: null);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidResponseTriggered(ref KsRaidResponseTriggeredEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            if (TryGetHolder(watchUid, out var holderUid) && Transform(holderUid).MapUid == args.RaidMapUid)
                Notify((watchUid, watchComponent), holderUid, watchComponent.ResponseSound, KsPopupMessage.Create(ResponseMessage), PopupType.MediumCaution);
        }
    }

    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        var query = EntityQueryEnumerator<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var watchComponent))
        {
            if (TryGetHolder(watchUid, out var holderUid) && Transform(holderUid).MapUid == args.RaidMapUid)
                Notify((watchUid, watchComponent), holderUid, watchComponent.PowerSound, KsPopupMessage.Create(PowerMessage, ("powered", args.Powered)), PopupType.Medium);
        }
    }

    /// <summary>
    ///     The Redacted have brought the purge forward: every watch held on that raid's map buzzes. Its popup says only
    ///         what the watch does, never why; the new time is on the dial.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidOverrideChanged(ref KsRaidOverrideChangedEvent args)
    {
        if (args.Stage != KsRaidOverrideStage.Running)
            return;

        var query = EntityQueryEnumerator<KsRaidWatchHeldComponent, KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var heldComponent, out var watchComponent))
        {
            if (Transform(heldComponent.HolderUid).MapUid == args.RaidMapUid)
                Notify((watchUid, watchComponent), heldComponent.HolderUid, watchComponent.BuzzSound, KsPopupMessage.Create(OverrideMessage), PopupType.MediumCaution);
        }
    }

    // Class events: the engine has Entity<T> handlers only for ref events (RA0054), so these keep the (uid, component, args) shape.
    [SubscribeLocalEvent]
    private void OnGotInserted(EntityUid uid, KsRaidWatchComponent component, EntGotInsertedIntoContainerMessage args)
    {
        UpdateHolder((uid, component));
    }

    // Class event, see above.
    [SubscribeLocalEvent]
    private void OnGotRemoved(EntityUid uid, KsRaidWatchComponent component, EntGotRemovedFromContainerMessage args)
    {
        UpdateHolder((uid, component));
    }

    /// <summary>
    ///     Garbles or clears the dial of every watch the mob holds, as it goes out into raw bluespace or comes back.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnExposureChanged(ref KsRaidExposureChangedEvent args)
    {
        // Only held watches, a handful.
        var query = EntityQueryEnumerator<KsRaidWatchHeldComponent, KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var heldComponent, out var watchComponent))
        {
            if (heldComponent.HolderUid != args.MobUid)
                continue;

            SetGarbled((watchUid, watchComponent), args.Exposed);
            if (args.Exposed)
                StopTicking((watchUid, watchComponent));
        }
    }

    /// <summary>
    ///     Once per radiation update: every held watch ticks, at a rate that follows what its holder takes, or stops. Only
    ///         held watches, a handful.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRadiationUpdated(RadiationSystemUpdatedEvent args)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KsRaidWatchHeldComponent, KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var heldComponent, out var watchComponent))
        {
            var rads = _receiverQuery.CompOrNull(heldComponent.HolderUid)?.CurrentRadiation ?? 0f;
            if (watchComponent.Garbled || watchComponent.TickSound == null || rads <= watchComponent.TickThreshold)
            {
                StopTicking((watchUid, watchComponent));
                continue;
            }

            var interval = watchComponent.SlowestTick / (1f + rads * watchComponent.TickGain);
            if (interval < watchComponent.FastestTick)
                interval = watchComponent.FastestTick;

            var tickingComponent = EnsureComp<KsRaidWatchTickingComponent>(watchUid);
            tickingComponent.Interval = interval;

            // The next tick is never further off than the new gap: a hotter room is heard at once.
            if (tickingComponent.NextTick == TimeSpan.Zero || tickingComponent.NextTick > now + interval)
                tickingComponent.NextTick = now + interval;

            SetRacing((watchUid, watchComponent), true);
        }
    }

    private void StopTicking(Entity<KsRaidWatchComponent> watch)
    {
        RemComp<KsRaidWatchTickingComponent>(watch.Owner);
        SetRacing(watch, false);
    }

    /// <summary>
    ///     Works out who holds the watch now, marks it held or not, and garbles its dial if they are out in raw
    ///         bluespace.
    /// </summary>
    private void UpdateHolder(Entity<KsRaidWatchComponent> watch)
    {
        // Taken out of its container on the way to deletion.
        if (TerminatingOrDeleted(watch.Owner))
            return;

        if (FindHolder(watch.Owner, out var holderUid))
            EnsureComp<KsRaidWatchHeldComponent>(watch.Owner).HolderUid = holderUid;
        else
        {
            RemComp<KsRaidWatchHeldComponent>(watch.Owner);
            StopTicking(watch);
        }

        SetGarbled(watch, holderUid.IsValid() && _decoherenceSystem.IsExposed(holderUid));
        if (watch.Comp.Garbled)
            StopTicking(watch);
    }

    /// <summary>
    ///     Keeps the routine buzz's schedule for every held watch whose time has come, and sends its popup to the
    ///         holder on the open raid's map; their client has sounded it already. A garbled watch's schedule waits, as its
    ///         client crackles instead. Only held watches: who holds a watch and whether its dial is garbled are kept by
    ///         events.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KsRaidWatchHeldComponent, KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var heldComponent, out var watchComponent))
        {
            if (watchComponent.Garbled || watchComponent.Phase != KsRaidWatchPhase.Active || now < watchComponent.NextBuzz)
                continue;

            // Off the raid's map: it looks again an interval on, rather than every tick.
            if (watchComponent.RaidMapUid is not { } raidMapUid || Transform(heldComponent.HolderUid).MapUid != raidMapUid)
            {
                SetNextBuzz((watchUid, watchComponent), now + watchComponent.BuzzInterval);
                continue;
            }

            Buzz((watchUid, watchComponent), heldComponent.HolderUid, watchComponent.EndTime - now);
        }

        var tickingQuery = EntityQueryEnumerator<KsRaidWatchTickingComponent, KsRaidWatchHeldComponent, KsRaidWatchComponent>();
        while (tickingQuery.MoveNext(out var watchUid, out var tickingComponent, out var heldComponent, out var watchComponent))
        {
            if (now < tickingComponent.NextTick)
                continue;

            tickingComponent.NextTick = now + tickingComponent.Interval;
            PlayToHolder(watchComponent.TickSound, heldComponent.HolderUid, watchUid);
        }
    }

    /// <summary>
    ///     The time left, to the holder alone, or static where the dial is garbled: the popup only, as the holder's
    ///         client sounds it. Puts the routine buzz an interval off.
    /// </summary>
    private void Buzz(Entity<KsRaidWatchComponent> watch, EntityUid holderUid, TimeSpan remaining)
    {
        SetNextBuzz(watch, _timing.CurTime + watch.Comp.BuzzInterval);
        PopupBuzz(watch, holderUid, remaining);
    }

    /// <summary>
    ///     A sound and a popup to the holder alone, or in raw bluespace the crackle and the static in their place.
    /// </summary>
    private void Notify(Entity<KsRaidWatchComponent> watch, EntityUid holderUid, SoundSpecifier? sound, KsPopupMessage message, PopupType type)
    {
        if (_decoherenceSystem.IsExposed(holderUid))
        {
            PlayToHolder(watch.Comp.CrackleSound, holderUid, watch.Owner);
            _popupSystem.PopupEntity(KsPopupMessage.Create(StaticMessage), holderUid, holderUid, type: PopupType.Small);
            return;
        }

        PlayToHolder(sound, holderUid, watch.Owner);
        _popupSystem.PopupEntity(message, holderUid, holderUid, type: type);
    }

    private void PlayToHolder(SoundSpecifier? sound, EntityUid holderUid, EntityUid watchUid)
    {
        _audioSystem.PlayEntity(sound, Filter.Entities(holderUid), watchUid, recordReplay: false);
    }

    /// <summary>
    ///     The mob holding the watch, as last worked out from its container (<see cref="UpdateHolder"/>).
    /// </summary>
    private bool TryGetHolder(EntityUid watchUid, out EntityUid holderUid)
    {
        holderUid = _heldQuery.CompOrNull(watchUid)?.HolderUid ?? EntityUid.Invalid;
        return holderUid.IsValid();
    }
}
