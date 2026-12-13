using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     The deploy pad's side of using it, run by both: the client predicts the pad starting (popup, sound, do-after) or
///         refusing, and what it says on examine, from the raid state the server networks on the pad. Sending anyone
///         into the raid is the server's alone (<see cref="KsRaidChargedUseSystem{TComp,TDoAfterEvent}.TryComplete"/>).
/// </summary>
public abstract partial class KsSharedRaidDeployPadSystem : KsRaidChargedUseSystem<KsRaidDeployPadComponent, KsRaidDeployDoAfterEvent>
{
    [Dependency] private IGameTiming _timing = default!;

    protected override KsRaidChargedUse GetChargedUse(KsRaidDeployPadComponent component)
    {
        return new KsRaidChargedUse(component.DeployDelay, component.DistanceThreshold, component.ChargeSound,
            component.RefuseSound, component.ChargingMessage);
    }

    protected override KsRaidDeployDoAfterEvent CreateDoAfterEvent()
    {
        return new KsRaidDeployDoAfterEvent();
    }

    /// <summary>
    ///     The pad sends anyone in only while a raid is open.
    /// </summary>
    protected override bool TryUse(Entity<KsRaidDeployPadComponent> entity, EntityUid userUid)
    {
        if (entity.Comp.State == KsRaidPadState.Open)
            return true;

        Refuse(entity, userUid);
        return false;
    }

    /// <summary>
    ///     The pad stays dark, saying why.
    /// </summary>
    protected override KsPopupMessage GetRefusal(Entity<KsRaidDeployPadComponent> entity)
    {
        return KsPopupMessage.Create(entity.Comp.ClosedMessage, ("state", entity.Comp.State), ("minutes", GetMinutes(entity.Comp)));
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidDeployPadComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(entity.Comp.ExamineMessage, ("state", entity.Comp.State), ("minutes", GetMinutes(entity.Comp))));
    }

    /// <summary>
    ///     Networks what the round's raids are doing to the pad, if it changed.
    /// </summary>
    protected void SetState(Entity<KsRaidDeployPadComponent> pad, KsRaidPadState state, TimeSpan? stateEnd)
    {
        if (pad.Comp.State == state && pad.Comp.StateEnd == stateEnd)
            return;

        pad.Comp.State = state;
        pad.Comp.StateEnd = stateEnd;
        Dirty(pad);
    }

    /// <summary>
    ///     The minutes, rounded up, until <see cref="KsRaidDeployPadComponent.StateEnd"/>; 0 where there is none.
    /// </summary>
    private int GetMinutes(KsRaidDeployPadComponent pad)
    {
        return pad.StateEnd is { } end
            ? Math.Max(1, (int) Math.Ceiling((end - _timing.CurTime).TotalMinutes))
            : 0;
    }
}
