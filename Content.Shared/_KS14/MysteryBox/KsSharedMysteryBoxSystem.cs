using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.MysteryBox;

/// <summary>
///     Drives the mystery box's state machine: opens it, presents the prize, and closes it when the prize is claimed or
///         expires. Predicted: the opener's click and the claim run on their client too, so the crate opens and closes
///         without a round trip.
/// </summary>
/// <remarks>
///     What only the server can do is left to it: rolling the prize (<see cref="RollPrizes"/>, delivered to clients in
///         <see cref="KsMysteryBoxComponent.Rolls"/>) and putting it in hands (<see cref="GivePrize"/>). Side effects of
///         the timeline itself (the presents popup, the close sound on expiry) are the server's too: no player's input
///         causes them, so there is no delay to hide.
/// </remarks>
public abstract partial class KsSharedMysteryBoxSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;

    /// <summary>
    ///     Fills <see cref="KsMysteryBoxComponent.Rolls"/> for a new activation. Returns false if the box cannot open.
    /// </summary>
    protected abstract bool RollPrizes(Entity<KsMysteryBoxComponent> entity);

    /// <summary>
    ///     Puts the rolled prize in <paramref name="user"/>'s hands. Server only.
    /// </summary>
    protected virtual void GivePrize(Entity<KsMysteryBoxComponent> entity, EntityUid user)
    {
    }

    [SubscribeLocalEvent]
    private void OnInteractHand(Entity<KsMysteryBoxComponent> entity, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (entity.Comp.State == KsMysteryBoxState.Standby)
        {
            Activate(entity, args.User);
            args.Handled = true;
        }
        else if (IsClaimable(entity.Comp.State))
        {
            Grant(entity, args.User);
            args.Handled = true;
        }
    }

    private void Activate(Entity<KsMysteryBoxComponent> entity, EntityUid user)
    {
        if (!RollPrizes(entity))
            return;

        entity.Comp.ActivatedAt = _gameTiming.CurTime;
        SetState(entity, KsMysteryBoxState.Choosing);

        // The client plays its own copy only on the first prediction; a re-prediction returns none, and must not lose
        // the one it is playing.
        if (_audioSystem.PlayPredicted(entity.Comp.JingleSound, entity.Owner, user) is { } jingle)
        {
            entity.Comp.JingleAudio = jingle.Entity;
            entity.Comp.OpenerSoundsActivatedAt = entity.Comp.ActivatedAt;
        }

        if (_audioSystem.PlayPredicted(entity.Comp.OpenSound, entity.Owner, user) is { } open)
            entity.Comp.OpenAudio = open.Entity;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<KsMysteryBoxComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (component.State == KsMysteryBoxState.Standby)
                continue;

            var entity = new Entity<KsMysteryBoxComponent>(uid, component);

            switch (component.State)
            {
                case KsMysteryBoxState.Choosing:
                    if (now < component.ActivatedAt + component.ChooseDuration)
                        break;

                    SetState(entity, KsMysteryBoxState.Presenting);

                    if (_netManager.IsServer && component.Rolls.Count > 0)
                    {
                        _popupSystem.PopupEntity(
                            KsPopupMessage.Create("ks-mystery-box-presents",
                                ("box", uid),
                                ("prize", new KsPopupPrototypeName(component.Rolls[^1]))),
                            uid, NearbyFilter(entity), recordReplay: true);
                    }
                    break;

                case KsMysteryBoxState.Presenting:
                    if (now < component.ActivatedAt + component.ChooseDuration + component.PresentDuration)
                        break;

                    SetState(entity, KsMysteryBoxState.Expiring);
                    break;

                case KsMysteryBoxState.Expiring:
                    if (now < component.ActivatedAt + component.ChooseDuration + component.PresentDuration + component.ExpireDuration)
                        break;

                    Close(entity, user: null);
                    break;

                case KsMysteryBoxState.CoolingDown:
                    if (now < component.ReadyAt)
                        break;

                    SetState(entity, KsMysteryBoxState.Standby);
                    break;
            }
        }
    }

    private void Grant(Entity<KsMysteryBoxComponent> entity, EntityUid user)
    {
        var uid = entity.Owner;

        // Named by prototype, as the prize itself is spawned by the server only. The rolls always reach a client
        // before the prize is claimable, bar a round trip longer than the whole choosing phase.
        if (entity.Comp.Rolls.Count > 0)
        {
            var prizeName = new KsPopupPrototypeName(entity.Comp.Rolls[^1]);
            _popupSystem.PopupEntity(
                KsPopupMessage.Create("ks-mystery-box-take-self",
                    ("user", user), ("prize", prizeName), ("box", uid)),
                uid, user);

            _popupSystem.PopupEntity(
                KsPopupMessage.Create("ks-mystery-box-take-others",
                    ("user", user), ("prize", prizeName), ("box", uid)),
                uid, NearbyFilter(entity).RemovePlayerByAttachedEntity(user), recordReplay: true);
        }

        // Each side stops its own jingle: the opener's client the copy it predicted, the server the one everyone else hears.
        _audioSystem.Stop(entity.Comp.JingleAudio);
        _audioSystem.PlayPredicted(entity.Comp.GrantSound, uid, user);
        Close(entity, user);

        GivePrize(entity, user);
    }

    /// <summary>
    ///     Closes the box and starts its cooldown. <paramref name="user"/> is whoever closed it by claiming the prize,
    ///         whose client predicts the close; null for a close on expiry, which only the server sounds.
    /// </summary>
    private void Close(Entity<KsMysteryBoxComponent> entity, EntityUid? user)
    {
        entity.Comp.ReadyAt = _gameTiming.CurTime + entity.Comp.CooldownDuration;
        SetState(entity, KsMysteryBoxState.CoolingDown);

        if (user != null)
            _audioSystem.PlayPredicted(entity.Comp.CloseSound, entity.Owner, user);
        else if (_netManager.IsServer)
            _audioSystem.PlayPvs(entity.Comp.CloseSound, entity.Owner);
    }

    /// <summary>
    ///     Moves the box to a new phase, and lights it while it is open. <see cref="SharedPointLightSystem"/> is networked,
    ///         so the light follows on every client.
    /// </summary>
    private void SetState(Entity<KsMysteryBoxComponent> entity, KsMysteryBoxState state)
    {
        entity.Comp.State = state;
        _pointLightSystem.SetEnabled(entity.Owner, IsOpen(state));
        Dirty(entity);
    }

    private Filter NearbyFilter(Entity<KsMysteryBoxComponent> entity) =>
        Filter.Empty().AddInRange(_transformSystem.GetMapCoordinates(entity.Owner), entity.Comp.MessageRange);

    /// <summary>
    ///     The times, measured from activation, at which the rolling prize prop changes icon. This is tgstation's
    ///         <c>loop_icon_changes</c>: each step's delay grows by one decisecond, so the changes slow down.
    /// </summary>
    public static List<TimeSpan> GetRollTimes(TimeSpan chooseDuration)
    {
        var times = new List<TimeSpan>();
        var chooseDeciseconds = (int)Math.Round(chooseDuration.TotalSeconds * 10);

        var delay = 1;
        var delta = 1;
        var counter = 0;
        while (counter + delta + delay < chooseDeciseconds)
        {
            delay += delta;
            counter += delay;
            times.Add(TimeSpan.FromSeconds(counter / 10.0));
        }

        if (times.Count == 0)
            times.Add(TimeSpan.Zero);

        return times;
    }

    /// <summary>
    ///     Whether the prize is currently claimable.
    /// </summary>
    public static bool IsClaimable(KsMysteryBoxState state) =>
        state is KsMysteryBoxState.Presenting or KsMysteryBoxState.Expiring;

    /// <summary>
    ///     Whether the box is open (the prop is visible).
    /// </summary>
    public static bool IsOpen(KsMysteryBoxState state) =>
        state is KsMysteryBoxState.Choosing or KsMysteryBoxState.Presenting or KsMysteryBoxState.Expiring;
}
