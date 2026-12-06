using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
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

        if (!entity.Comp.Live)
        {
            Refuse(entity, args.User);
            return;
        }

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

        // The raid may have ended while the point locked on.
        if (!entity.Comp.Live)
        {
            Refuse(entity, args.User);
            return;
        }

        Extract(entity, args.User);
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
    }

    /// <summary>
    ///     The point is dead.
    /// </summary>
    /// <param name="predicted">
    ///     Whether the user's client runs this too, and has shown it at once: the server's copy is then matched to it.
    ///         False for a refusal only the server can know, whose sound the server plays to the user as well.
    /// </param>
    protected void Refuse(Entity<KsExtractionPointComponent> point, EntityUid userUid, bool predicted = true)
    {
        _popupSystem.PopupEntity(KsPopupMessage.Create(DeadMessage), point, userUid, type: PopupType.SmallCaution);

        if (predicted)
            _audioSystem.PlayPredicted(point.Comp.RefuseSound, point, userUid);
        else
            _audioSystem.PlayPvs(point.Comp.RefuseSound, point);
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
