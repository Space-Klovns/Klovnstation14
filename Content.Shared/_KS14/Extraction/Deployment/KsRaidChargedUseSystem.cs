using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Deployment;

/// <summary>
///     A raid fixture used by holding on to it (the deploy pad, the extraction point), run by both sides. A use is
///         checked (<see cref="TryUse"/>, which refuses the user itself), starts a do-after with a popup and a sound,
///         and is checked again when the do-after completes, before the server acts on it (<see cref="TryComplete"/>).
///         The client predicts the start or the refusal from what the server networks on the fixture.
/// </summary>
/// <typeparam name="TComp">The fixture's component.</typeparam>
/// <typeparam name="TDoAfterEvent">The do-after raised at the fixture when the user has held on long enough.</typeparam>
public abstract partial class KsRaidChargedUseSystem<TComp, TDoAfterEvent> : EntitySystem
    where TComp : Component
    where TDoAfterEvent : DoAfterEvent
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Explicit: the component and the event are this class's own type parameters, which the generator can't bind.
        SubscribeLocalEvent<TComp, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<TComp, TDoAfterEvent>(OnDoAfter);
    }

    /// <summary>
    ///     The fixture's delay, distance, sounds and starting message.
    /// </summary>
    protected abstract KsRaidChargedUse GetChargedUse(TComp component);

    /// <summary>
    ///     A new do-after event for one use. Not <c>new TDoAfterEvent()</c>: the sandbox refuses the
    ///         <c>Activator</c> call that compiles to.
    /// </summary>
    protected abstract TDoAfterEvent CreateDoAfterEvent();

    /// <summary>
    ///     Whether the user may use the fixture now. Not pure: a refusal is shown to the user (<see cref="Refuse"/>), in
    ///         the fixture's own words, before this returns false.
    /// </summary>
    protected abstract bool TryUse(Entity<TComp> entity, EntityUid userUid);

    /// <summary>
    ///     The fixture's refusal when no other reason is given.
    /// </summary>
    protected abstract KsPopupMessage GetRefusal(Entity<TComp> entity);

    /// <summary>
    ///     Acts on a completed use, which passed <see cref="TryUse"/> once more. Server only: false, and the user is
    ///         refused by the server alone, if it can't be done after all. The client leaves it to the server and
    ///         returns true.
    /// </summary>
    protected virtual bool TryComplete(Entity<TComp> entity, EntityUid userUid)
    {
        return true;
    }

    private void OnActivate(Entity<TComp> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (!TryUse(entity, args.User))
            return;

        var use = GetChargedUse(entity.Comp);
        var doAfter = new DoAfterArgs(EntityManager, args.User, use.Delay, CreateDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
            DistanceThreshold = use.DistanceThreshold,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfter))
            return;

        var startedEvent = new KsRaidChargeStartedEvent(args.User);
        RaiseLocalEvent(entity, ref startedEvent);

        _popupSystem.PopupEntity(KsPopupMessage.Create(use.ChargingMessage, ("user", args.User)), entity, type: PopupType.Medium);
        _audioSystem.PlayPredicted(use.ChargeSound, entity, args.User);
    }

    private void OnDoAfter(Entity<TComp> entity, ref TDoAfterEvent args)
    {
        var endedEvent = new KsRaidChargeEndedEvent(args.User);
        RaiseLocalEvent(entity, ref endedEvent);

        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // What the use depends on may have changed while the user held on.
        if (!TryUse(entity, args.User))
            return;

        if (!TryComplete(entity, args.User))
            Refuse(entity, args.User, predicted: false);
    }

    /// <summary>
    ///     The fixture turns the user away: a popup and a sound for the user alone.
    /// </summary>
    /// <param name="message">
    ///     The reason; the fixture's own (<see cref="GetRefusal"/>) if null.
    /// </param>
    /// <param name="sound">
    ///     The sound of the refusal; the fixture's own (<see cref="KsRaidChargedUse.RefuseSound"/>) if null.
    /// </param>
    /// <param name="predicted">
    ///     Whether the user's client runs this too, and has shown it at once: the server's copies are then matched to
    ///         it. False for a refusal only the server can know, whose sound the server plays to the user alone.
    /// </param>
    protected void Refuse(Entity<TComp> entity, EntityUid userUid, KsPopupMessage? message = null, SoundSpecifier? sound = null, bool predicted = true)
    {
        _popupSystem.PopupEntity(message ?? GetRefusal(entity), entity, userUid, type: PopupType.SmallCaution);

        sound ??= GetChargedUse(entity.Comp).RefuseSound;
        if (predicted)
            _audioSystem.PlayPredicted(sound, entity, userUid);
        else
            _audioSystem.PlayEntity(sound, userUid, entity.Owner);
    }
}
