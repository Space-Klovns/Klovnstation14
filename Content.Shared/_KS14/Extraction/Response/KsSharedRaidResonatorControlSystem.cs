using Content.Shared.Audio;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Extraction.Response;

/// <summary>
///     The resonator damping control, run by both sides so the client predicts using it: its screen and hum follow the
///         stage the server's override sets, it says what it is doing when examined, and a contractor can work at it to
///         stop the override.
/// </summary>
public sealed partial class KsSharedRaidResonatorControlSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSoundSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>
    ///     Sets what the console is doing, with its screen and its hum. <paramref name="end"/> is when the wind-up completes,
    ///         or the purge comes.
    /// </summary>
    public void SetStage(Entity<KsRaidResonatorControlComponent> console, KsRaidResonatorControlStage stage, TimeSpan end = default)
    {
        console.Comp.Stage = stage;
        console.Comp.WindUpEnd = stage == KsRaidResonatorControlStage.WindingUp ? end : TimeSpan.Zero;
        console.Comp.PurgeEnd = stage == KsRaidResonatorControlStage.Running ? end : TimeSpan.Zero;
        if (stage == KsRaidResonatorControlStage.Idle)
            console.Comp.Defended = false;

        Dirty(console);

        _appearanceSystem.SetData(console.Owner, KsRaidResonatorControlVisuals.Stage, stage);
        _ambientSoundSystem.SetAmbience(console.Owner, stage != KsRaidResonatorControlStage.Idle);
    }

    /// <summary>
    ///     Tells everyone on the raid map how far its override has got. Server only.
    /// </summary>
    public void SetNotice(EntityUid mapUid, KsRaidResonatorControlStage stage)
    {
        var noticeComponent = EnsureComp<KsRaidOverrideNoticeComponent>(mapUid);
        if (noticeComponent.Stage == stage)
            return;

        noticeComponent.Stage = stage;
        Dirty(mapUid, noticeComponent);
    }

    /// <summary>
    ///     Sets whether any of the crew stands near enough to keep a contractor off, if that changed.
    /// </summary>
    public void SetDefended(Entity<KsRaidResonatorControlComponent> console, bool defended)
    {
        if (console.Comp.Defended == defended)
            return;

        console.Comp.Defended = defended;
        Dirty(console);
    }

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsRaidResonatorControlComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (entity.Comp.Stage == KsRaidResonatorControlStage.Idle)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.NothingToAbortLine), entity, args.User);
            return;
        }

        if (entity.Comp.Defended)
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.DefendedLine), entity, args.User, type: PopupType.SmallCaution);
            _audioSystem.PlayPredicted(entity.Comp.DeniedSound, entity, args.User);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, entity.Comp.AbortDelay, new KsRaidResonatorAbortDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        if (_doAfterSystem.TryStartDoAfter(doAfter))
            _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.StartAbortLine), entity, args.User);
    }

    [SubscribeLocalEvent]
    private void OnAbortDoAfter(Entity<KsRaidResonatorControlComponent> entity, ref KsRaidResonatorAbortDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // The crew may have come back, or the override stopped by another hand, while the user worked.
        if (entity.Comp.Stage == KsRaidResonatorControlStage.Idle || entity.Comp.Defended)
        {
            _audioSystem.PlayPredicted(entity.Comp.DeniedSound, entity, args.User);
            return;
        }

        var ev = new KsRaidResonatorAbortRequestedEvent(args.User);
        RaiseLocalEvent(entity.Owner, ref ev);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidResonatorControlComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var now = _gameTiming.CurTime;
        switch (entity.Comp.Stage)
        {
            case KsRaidResonatorControlStage.WindingUp:
                var left = Math.Max((int) Math.Ceiling((entity.Comp.WindUpEnd - now).TotalSeconds), 0);
                args.PushMarkup(Loc.GetString(entity.Comp.ExamineWindingUp, ("seconds", left)));
                break;
            case KsRaidResonatorControlStage.Running:
                var (minutes, seconds) = KsRaidTime.SplitTime(entity.Comp.PurgeEnd - now);
                args.PushMarkup(Loc.GetString(entity.Comp.ExamineRunning, ("minutes", minutes), ("seconds", seconds)));
                break;
            default:
                args.PushMarkup(Loc.GetString(entity.Comp.ExamineIdle));
                break;
        }
    }
}
