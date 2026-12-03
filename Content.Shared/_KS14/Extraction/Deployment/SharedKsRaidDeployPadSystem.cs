using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     The deploy pad's side of using it, run by both: the client predicts the pad starting (popup, sound, do-after) or
///         refusing, and what it says on examine, from the raid state the server networks on the pad. Sending anyone
///         into the raid is the server's alone (<see cref="Deploy"/>).
/// </summary>
public abstract partial class SharedKsRaidDeployPadSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const string ClosedMessage = "ks-extraction-pad-closed";
    private const string ChargingMessage = "ks-extraction-pad-charging";
    private const string ExamineMessage = "ks-extraction-pad-examine";

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsRaidDeployPadComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (entity.Comp.State != KsRaidPadState.Open)
        {
            Refuse(entity, args.User);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, entity.Comp.DeployDelay, new KsRaidDeployDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfter))
            return;

        _popupSystem.PopupEntity(KsPopupMessage.Create(ChargingMessage, ("user", args.User)), entity, PopupType.Medium);
        _audioSystem.PlayPredicted(entity.Comp.ChargeSound, entity, args.User);
    }

    [SubscribeLocalEvent]
    private void OnDeployDoAfter(Entity<KsRaidDeployPadComponent> entity, ref KsRaidDeployDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // The raid may have closed while the pad charged.
        if (entity.Comp.State != KsRaidPadState.Open)
        {
            Refuse(entity, args.User);
            return;
        }

        Deploy(entity, args.User);
    }

    /// <summary>
    ///     Sends the user into the open raid, or refuses them if that can't be done after all. Server only: the client
    ///         does not know the raid map's insertions, and the move between maps is not predicted.
    /// </summary>
    protected virtual void Deploy(Entity<KsRaidDeployPadComponent> pad, EntityUid userUid)
    {
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidDeployPadComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ExamineMessage, ("state", StateKey(entity.Comp.State)), ("minutes", GetMinutes(entity.Comp))));
    }

    /// <summary>
    ///     The pad stays dark, saying why. Predicted: the user's client shows it at once, the server's copy is matched
    ///         to it.
    /// </summary>
    protected void Refuse(Entity<KsRaidDeployPadComponent> pad, EntityUid userUid)
    {
        _popupSystem.PopupEntity(
            KsPopupMessage.Create(ClosedMessage, ("state", StateKey(pad.Comp.State)), ("minutes", GetMinutes(pad.Comp))),
            pad,
            userUid,
            PopupType.SmallCaution);
        _audioSystem.PlayPredicted(pad.Comp.RefuseSound, pad, userUid);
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

    /// <summary>
    ///     The selector the locale strings choose by.
    /// </summary>
    private static string StateKey(KsRaidPadState state)
    {
        return state switch
        {
            KsRaidPadState.Open => "open",
            KsRaidPadState.Closing => "closing",
            KsRaidPadState.Waiting => "waiting",
            KsRaidPadState.Preparing => "preparing",
            _ => "offline",
        };
    }
}
