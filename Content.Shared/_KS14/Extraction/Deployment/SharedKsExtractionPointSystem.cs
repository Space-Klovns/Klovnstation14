using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     The extraction point's side of using it, run by both: the client predicts the point locking on (popup, sound,
///         do-after) or refusing, and its examine text, from whether the server networks it as live. Taking anyone
///         out of the raid is the server's alone (<see cref="Extract"/>).
/// </summary>
public abstract partial class SharedKsExtractionPointSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    private static readonly LocId DeadMessage = "ks-extraction-beacon-dead";
    private static readonly LocId ChargingMessage = "ks-extraction-beacon-charging";
    private static readonly LocId ExamineMessage = "ks-extraction-beacon-examine";

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsExtractionPointComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (!CanUse(entity, args.User))
            return;

        var doAfter = new DoAfterArgs(EntityManager, args.User, entity.Comp.ExtractDelay, new KsRaidExtractDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
            DistanceThreshold = 1.5f,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfter))
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create(ChargingMessage, ("user", args.User)), entity, type: PopupType.Medium);
        _audioSystem.PlayPredicted(entity.Comp.ChargeSound, entity, args.User);
    }

    [SubscribeLocalEvent]
    private void OnExtractDoAfter(Entity<KsExtractionPointComponent> entity, ref KsRaidExtractDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // The raid may have ended, or the point's condition failed, while it locked on.
        if (!CanUse(entity, args.User))
            return;

        Extract(entity, args.User);
    }

    /// <summary>
    ///     Whether the user may use the point now: the raid is open and no condition of the point's kind refuses. A refusal
    ///         is shown to the user, in the kind's own words.
    /// </summary>
    private bool CanUse(Entity<KsExtractionPointComponent> point, EntityUid userUid)
    {
        if (!point.Comp.Live)
        {
            Refuse(point, userUid);
            return false;
        }

        if (CanExtract(point, userUid, out var refusal))
            return true;

        Refuse(point, userUid, refusal.Refusal, refusal.RefuseSound);
        return false;
    }

    /// <summary>
    ///     Asks the point's kind whether the user may take it. Pure: it changes nothing, and says nothing to the user.
    /// </summary>
    /// <param name="answer">
    ///     The answer, with the reason and the sound of the refusal if there is one.
    /// </param>
    public bool CanExtract(EntityUid pointUid, EntityUid userUid, out KsCanExtractEvent answer)
    {
        answer = new KsCanExtractEvent(userUid);
        RaiseLocalEvent(pointUid, ref answer);
        return !answer.Refused;
    }

    /// <summary>
    ///     Takes the user to a return point, or refuses them if that can't be done after all. Server only: return points
    ///         are server knowledge, and the move between maps is not predicted.
    /// </summary>
    protected virtual void Extract(Entity<KsExtractionPointComponent> point, EntityUid userUid)
    {
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExtractionPointComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ExamineMessage, ("live", entity.Comp.Live)));

        // What a live point is waiting for.
        if (entity.Comp.Live && !CanExtract(entity, args.Examiner, out var refusal) && refusal.Refusal is { } reason)
            args.PushMarkup(reason.Format(EntityManager));
    }

    /// <summary>
    ///     The point turns the user away: dead, or with the reason its kind gave.
    /// </summary>
    /// <param name="message">
    ///     The reason; the point being dead if null.
    /// </param>
    /// <param name="sound">
    ///     The sound of the refusal; the point's own if null.
    /// </param>
    /// <param name="predicted">
    ///     Whether the user's client runs this too, and has shown it at once: the server's copy is then matched to it.
    ///         False for a refusal only the server can know, whose sound the server plays to the user as well.
    /// </param>
    protected void Refuse(Entity<KsExtractionPointComponent> point, EntityUid userUid, KsPopupMessage? message = null, SoundSpecifier? sound = null, bool predicted = true)
    {
        _popupSystem.PopupEntity(message ?? KsPopupMessage.Create(DeadMessage), point, userUid, type: PopupType.SmallCaution);

        sound ??= point.Comp.RefuseSound;
        if (predicted)
            _audioSystem.PlayPredicted(sound, point, userUid);
        else
            _audioSystem.PlayPvs(sound, point);
    }

    /// <summary>
    ///     Networks whether the raid the point stands in is open, if it changed.
    /// </summary>
    protected void SetLive(Entity<KsExtractionPointComponent> point, bool live)
    {
        if (point.Comp.Live == live)
            return;

        point.Comp.Live = live;
        Dirty(point);

        var ev = new KsExtractionPointLiveChangedEvent(point.Owner, live);
        RaiseLocalEvent(ref ev);
    }
}

/// <summary>
///     Broadcast when an extraction point goes live or dead.
/// </summary>
[ByRefEvent]
public readonly record struct KsExtractionPointLiveChangedEvent(EntityUid PointUid, bool Live);
