using Content.Shared._KS14.PopupLocalization;
using Content.Server.Nuke;
using Content.Shared.GameTicking.Components;
using Content.Shared.Station.Components;
using Content.Shared.Nuke;
using Content.Server.Chat.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Content.Server.Popups;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Content.Server.StationEvents.Events;
using Content.Server._KS14.StationEvents.Components;

// wizden-april-fools-2025 nuke-calibration -> ks14 port:
namespace Content.Server._KS14.StationEvents.Events;

public sealed partial class NukeCalibrationRule : StationEventSystem<NukeCalibrationRuleComponent>
{
    [Dependency] private NukeSystem _nukeSystem = default!;
    [Dependency] private ChatSystem _chatSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private PopupSystem _popups = default!;
    [Dependency] private TransformSystem _transform = default!;

    protected override void Started(EntityUid uid, NukeCalibrationRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (!TryGetRandomStation(out var affectedStation))
            return;

        component.AffectedStation = affectedStation.Value;
        component.FirstAnnouncementAt = Timing.CurTime + component.FirstAnnouncementDelay;

        var nukeQuery = AllEntityQuery<NukeComponent, TransformComponent>();
        while (nukeQuery.MoveNext(out var nuke, out var nukeComponent, out var nukeTransform))
        {
            // let's not arm the nuke if it isn't on station
            if (CompOrNull<StationMemberComponent>(nukeTransform.GridUid)?.Station != affectedStation)
                continue;

            if (nukeComponent.Status == NukeStatus.ARMED)
                continue;

            // If it isn't anchored, then try to anchor it. If we can't anchor it, just continue.
            if (!nukeTransform.Anchored)
                if (!_transform.AnchorEntity(nuke, nukeTransform))
                    continue;

            // Before arming: an armed nuke that loses its disk disarms.
            var diskUid = nukeComponent.DiskSlot.Item;
            if (diskUid != null)
                _transform.SetCoordinates(diskUid.Value, nukeTransform.Coordinates);

            _nukeSystem.SetRemainingTime(nuke, (float)component.NukeTimer.TotalSeconds);
            _nukeSystem.ArmBomb(nuke, nukeComponent);
            component.AffectedNuke = nuke;

            _popups.PopupEntity(
                KsPopupMessage.Create(diskUid == null
                    ? "station-event-nuke-calibration-arm-popup"
                    : "station-event-nuke-calibration-arm-and-disk-ejected-popup"),
                nuke,
                PopupType.LargeCaution);

            break;
        }
    }

    protected override void Ended(EntityUid uid, NukeCalibrationRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);

        if (!TryComp<NukeComponent>(component.AffectedNuke, out var nukeComp))
            return;

        // Lucky enough, so nuke gets disarmed for you :D
        if (RobustRandom.NextFloat() <= component.AutoDisarmChance)
        {
            // 220
            _nukeSystem.SetRemainingTime(component.AffectedNuke, nukeComp.Timer);
            if (nukeComp.Status != NukeStatus.ARMED)
                return;

            _nukeSystem.DisarmBomb(component.AffectedNuke, nukeComp);
            _chatSystem.DispatchGlobalAnnouncement(Loc.GetString("station-event-nuke-calibration-disarm-success-announcement"), playSound: false, colorOverride: Color.Green);
            _audioSystem.PlayGlobal(component.AutoDisarmSuccessSound, Filter.Broadcast(), true);

            return;
        }

        if (nukeComp.Status != NukeStatus.ARMED)
            return;

        // oops
        _nukeSystem.SetDiskBypassEnabled(component.AffectedNuke, true, true, nukeComp);
        _chatSystem.DispatchGlobalAnnouncement(Loc.GetString("station-event-nuke-calibration-disarm-fail-announcement"), playSound: false, colorOverride: Color.Crimson);
        _audioSystem.PlayGlobal(component.AutoDisarmFailedSound, Filter.Broadcast(), true);
    }

    protected override void ActiveTick(EntityUid uid, NukeCalibrationRuleComponent component, GameRuleComponent gameRule, float frameTime)
    {
        base.ActiveTick(uid, component, gameRule, frameTime);

        if (component.FirstAnnouncementMade == true)
            return;

        if (component.FirstAnnouncementAt is not { } announceAt || Timing.CurTime < announceAt)
            return;

        component.FirstAnnouncementMade = true;

        // It says that the nuke is armed. There may have been none to arm, or it may have come loose or been destroyed since.
        if (!TryComp<NukeComponent>(component.AffectedNuke, out var nukeComponent) || nukeComponent.Status != NukeStatus.ARMED)
            return;

        _chatSystem.DispatchGlobalAnnouncement(Loc.GetString("station-event-nuke-calibration-midway-announcement"), colorOverride: Color.Yellow);
    }
}
