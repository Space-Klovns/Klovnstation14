using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     The extraction point's side of using it, run by both: the client predicts the point locking on (popup, sound,
///         do-after) or refusing, and its examine text, from whether the server networks it as live. Taking anyone
///         out of the raid is the server's alone (<see cref="KsRaidChargedUseSystem{TComp,TDoAfterEvent}.TryComplete"/>).
/// </summary>
public abstract partial class KsSharedExtractionPointSystem : KsRaidChargedUseSystem<KsExtractionPointComponent, KsRaidExtractDoAfterEvent>
{
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    protected override KsRaidChargedUse GetChargedUse(KsExtractionPointComponent component)
    {
        return new KsRaidChargedUse(component.ExtractDelay, component.DistanceThreshold, component.ChargeSound,
            component.RefuseSound, component.ChargingMessage);
    }

    protected override KsRaidExtractDoAfterEvent CreateDoAfterEvent()
    {
        return new KsRaidExtractDoAfterEvent();
    }

    /// <summary>
    ///     The raid is open and no condition of the point's kind refuses; a refusal is in the kind's own words.
    /// </summary>
    protected override bool TryUse(Entity<KsExtractionPointComponent> entity, EntityUid userUid)
    {
        if (!entity.Comp.Live)
        {
            Refuse(entity, userUid);
            return false;
        }

        if (CanExtract(entity, userUid, out var refusal))
            return true;

        Refuse(entity, userUid, refusal.Refusal, refusal.RefuseSound);
        return false;
    }

    /// <summary>
    ///     The point is dead.
    /// </summary>
    protected override KsPopupMessage GetRefusal(Entity<KsExtractionPointComponent> entity)
    {
        return KsPopupMessage.Create(entity.Comp.DeadMessage);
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

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExtractionPointComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(entity.Comp.ExamineMessage, ("live", entity.Comp.Live)));

        // What a live point is waiting for.
        if (entity.Comp.Live && !CanExtract(entity, args.Examiner, out var refusal) && refusal.Refusal is { } reason)
            args.PushMarkup(reason.Format(EntityManager));
    }

    /// <summary>
    ///     Networks whether the raid the point stands in is open, if it changed.
    /// </summary>
    protected void SetLive(Entity<KsExtractionPointComponent> point, bool live)
    {
        live &= !point.Comp.Retired;
        if (point.Comp.Live == live)
            return;

        point.Comp.Live = live;
        Dirty(point);
        _appearanceSystem.SetData(point, KsExtractionPointVisuals.Live, live);

        var ev = new KsExtractionPointLiveChangedEvent(point.Owner, live);
        RaiseLocalEvent(ref ev);
    }
}

/// <summary>
///     Broadcast when an extraction point goes live or dead.
/// </summary>
[ByRefEvent]
public readonly record struct KsExtractionPointLiveChangedEvent(EntityUid PointUid, bool Live);
