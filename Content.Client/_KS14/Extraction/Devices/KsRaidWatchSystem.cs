using Content.Shared._KS14.Extraction.Devices;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;

namespace Content.Client._KS14.Extraction.Devices;

/// <summary>
///     The client's copy of the chronometer: the dial, and the buzzing of a watch the local player holds, on this
///         client's own clock from the schedule the server networks (the end time, the warnings, when the routine buzz
///         is due, the raid map). So a warning sounds on the tick it is due, however late the server's word would be;
///         the server sends the same popup on the same tick, which is matched to this one. The crackle of a garbled dial
///         is this client's alone. The purge, the stutters and the radiation ticks are the server's.
/// </summary>
public sealed partial class KsRaidWatchSystem : SharedKsRaidWatchSystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private EntityQuery<KsRaidWatchAlarmComponent> _alarmQuery = default!;

    /// <summary>
    ///     Put on or taken off, picked up or dropped: whether the local player carries it now.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnInserted(Entity<KsRaidWatchComponent> entity, ref EntGotInsertedIntoContainerMessage args)
    {
        RefreshAlarm(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnRemoved(Entity<KsRaidWatchComponent> entity, ref EntGotRemovedFromContainerMessage args)
    {
        RefreshAlarm(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent args)
    {
        RefreshAllAlarms();
    }

    [SubscribeLocalEvent]
    private void OnLocalPlayerDetached(LocalPlayerDetachedEvent args)
    {
        RefreshAllAlarms();
    }

    private void RefreshAllAlarms()
    {
        var query = AllEntityQuery<KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out _))
        {
            RefreshAlarm(watchUid);
        }
    }

    /// <summary>
    ///     Keeps the client's own clock on a watch straight in a container of the local player's: a hand or a slot,
    ///         which <see cref="Update"/> tells apart. Only the container's owner, as the hands' and inventory's own
    ///         state may come after the container's.
    /// </summary>
    private void RefreshAlarm(EntityUid watchUid)
    {
        var carried = _playerManager.LocalEntity is { } localUid
            && _containerSystem.TryGetContainingContainer((watchUid, null, null), out var container)
            && container.Owner == localUid;

        if (carried)
            EnsureComp<KsRaidWatchAlarmComponent>(watchUid);
        else if (_alarmQuery.HasComp(watchUid))
            RemComp<KsRaidWatchAlarmComponent>(watchUid);
    }

    /// <summary>
    ///     A timer, so it runs every tick; once per tick, not again on each re-prediction. Only a watch on the local
    ///         player, which the container and attach events above mark: in practice one, or none.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted || _playerManager.LocalEntity is not { } localUid)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<KsRaidWatchAlarmComponent, KsRaidWatchComponent>();
        while (query.MoveNext(out var watchUid, out var alarmComponent, out var watchComponent))
        {
            // In a hand or a slot, not some other container of the mob's.
            if (!FindHolder(watchUid, out var holderUid) || holderUid != localUid)
                continue;

            Tick((watchUid, watchComponent, alarmComponent), holderUid, now);
        }
    }

    private void Tick(Entity<KsRaidWatchComponent, KsRaidWatchAlarmComponent> watch, EntityUid holderUid, TimeSpan now)
    {
        var (watchUid, watchComponent, alarmComponent) = watch;

        if (watchComponent.Phase != KsRaidWatchPhase.Active)
        {
            alarmComponent.SeenEndTime = TimeSpan.Zero;
            CrackleIfGarbled(watch, now);
            return;
        }

        // A new raid, a moved end, or a watch just taken up: warnings already behind are not given now, as the
        // server skips them too.
        if (alarmComponent.SeenEndTime != watchComponent.EndTime)
        {
            alarmComponent.SeenEndTime = watchComponent.EndTime;
            alarmComponent.CheckedUntil = now;
            return;
        }

        // A warning is due on the tick the time left first reaches it, as the rule gives it.
        var remaining = watchComponent.EndTime - now;
        var previousRemaining = watchComponent.EndTime - alarmComponent.CheckedUntil;
        alarmComponent.CheckedUntil = now;
        foreach (var warning in watchComponent.Warnings)
        {
            if (remaining > warning || previousRemaining <= warning)
                continue;

            Buzz((watchUid, watchComponent), holderUid, warning, now, alarmComponent);
        }

        if (CrackleIfGarbled(watch, now))
            return;

        // The routine buzz: as the server schedules it, or an interval after this client's last buzz, which the
        // server has rescheduled from and whose new time may not be here yet.
        var nextBuzz = watchComponent.NextBuzz > alarmComponent.LastBuzz + watchComponent.BuzzInterval
            ? watchComponent.NextBuzz
            : alarmComponent.LastBuzz + watchComponent.BuzzInterval;
        if (now < nextBuzz)
            return;

        if (watchComponent.RaidMapUid is not { } raidMapUid || Transform(holderUid).MapUid != raidMapUid)
        {
            alarmComponent.LastBuzz = now;
            return;
        }

        Buzz((watchUid, watchComponent), holderUid, remaining, now, alarmComponent);
    }

    private void Buzz(Entity<KsRaidWatchComponent> watch, EntityUid holderUid, TimeSpan remaining, TimeSpan now, KsRaidWatchAlarmComponent alarmComponent)
    {
        alarmComponent.LastBuzz = now;
        if (watch.Comp.Garbled)
            alarmComponent.NextCrackle = now + watch.Comp.CrackleInterval;

        PlayLocal(watch.Comp.Garbled ? watch.Comp.CrackleSound : watch.Comp.BuzzSound, watch.Owner);
        PopupBuzz(watch, holderUid, remaining);
    }

    /// <summary>
    ///     A garbled dial crackles now and then, in place of the routine buzz.
    /// </summary>
    private bool CrackleIfGarbled(Entity<KsRaidWatchComponent, KsRaidWatchAlarmComponent> watch, TimeSpan now)
    {
        var (watchUid, watchComponent, alarmComponent) = watch;
        if (!watchComponent.Garbled)
            return false;

        if (now >= alarmComponent.NextCrackle)
        {
            alarmComponent.NextCrackle = now + watchComponent.CrackleInterval;
            PlayLocal(watchComponent.CrackleSound, watchUid);
        }

        return true;
    }

    private void PlayLocal(SoundSpecifier? sound, EntityUid watchUid)
    {
        _audioSystem.PlayEntity(sound, Filter.Local(), watchUid, recordReplay: false);
    }
}
