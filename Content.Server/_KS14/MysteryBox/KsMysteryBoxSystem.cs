using Content.Shared._KS14.MysteryBox;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.MysteryBox;

/// <summary>
///     Drives the mystery box's state machine on the server: opens it, rolls the prize, presents it, and grants it
///         when claimed or closes it when it expires.
/// </summary>
public sealed partial class KsMysteryBoxSystem : KsSharedMysteryBoxSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPointLightSystem _pointLightSystem = default!;

    [SubscribeLocalEvent]
    private void OnInteractHand(Entity<KsMysteryBoxComponent> entity, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (entity.Comp.State == KsMysteryBoxState.Standby)
        {
            Activate(entity);
            args.Handled = true;
        }
        else if (IsClaimable(entity.Comp.State))
        {
            Grant(entity, args.User);
            args.Handled = true;
        }
    }

    private void Activate(Entity<KsMysteryBoxComponent> entity)
    {
        var pool = GetPool(entity);
        if (pool.Count == 0)
        {
            Log.Error($"Mystery box {ToPrettyString(entity)} has an empty prize pool.");
            return;
        }

        entity.Comp.Rolls.Clear();
        foreach (var _ in GetRollTimes(entity.Comp.ChooseDuration))
            entity.Comp.Rolls.Add(_random.Pick(pool));

        entity.Comp.ActivatedAt = _gameTiming.CurTime;
        SetState(entity, KsMysteryBoxState.Choosing);

        entity.Comp.JingleAudio = _audioSystem.PlayPvs(entity.Comp.JingleSound, entity.Owner)?.Entity;
        _audioSystem.PlayPvs(entity.Comp.OpenSound, entity.Owner);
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

                    var presentFilter = Filter.Empty()
                        .AddInRange(_transformSystem.GetMapCoordinates(uid), component.MessageRange);
                    _popupSystem.PopupEntity(
                        KsPopupMessage.Create("ks-mystery-box-presents",
                            ("box", uid),
                            ("prize", new KsPopupPrototypeName(component.Rolls[^1]))),
                        uid, presentFilter, recordReplay: true);
                    break;

                case KsMysteryBoxState.Presenting:
                    if (now < component.ActivatedAt + component.ChooseDuration + component.PresentDuration)
                        break;

                    SetState(entity, KsMysteryBoxState.Expiring);
                    break;

                case KsMysteryBoxState.Expiring:
                    if (now < component.ActivatedAt + component.ChooseDuration + component.PresentDuration + component.ExpireDuration)
                        break;

                    Close(entity);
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
        var prize = SpawnAtPosition(entity.Comp.Rolls[^1], Transform(uid).Coordinates);

        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-mystery-box-take-self",
                ("user", user), ("prize", prize), ("box", uid)),
            uid, user);

        var takeFilter = Filter.Empty()
            .AddInRange(_transformSystem.GetMapCoordinates(uid), entity.Comp.MessageRange)
            .RemovePlayerByAttachedEntity(user);
        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-mystery-box-take-others",
                ("user", user), ("prize", prize), ("box", uid)),
            uid, takeFilter, recordReplay: true);

        _audioSystem.Stop(entity.Comp.JingleAudio);
        _audioSystem.PlayPvs(entity.Comp.GrantSound, uid);
        Close(entity);

        _handsSystem.PickupOrDrop(user, prize, dropNear: true);

        if (entity.Comp.GrantExtraMagazine
            && HasComp<ItemSlotsComponent>(prize)
            && _itemSlotsSystem.TryGetSlot(prize, SharedGunSystem.MagazineSlot, out var slot)
            && slot.StartingItem is { } magazine)
        {
            var spare = SpawnAtPosition(magazine, Transform(uid).Coordinates);
            _handsSystem.PickupOrDrop(user, spare, dropNear: true);
        }
    }

    private void Close(Entity<KsMysteryBoxComponent> entity)
    {
        entity.Comp.ReadyAt = _gameTiming.CurTime + entity.Comp.CooldownDuration;
        SetState(entity, KsMysteryBoxState.CoolingDown);

        _audioSystem.PlayPvs(entity.Comp.CloseSound, entity.Owner);
    }

    /// <summary>
    ///     Moves the box to a new phase, and lights it while it is open. The server owns the state machine, and
    ///         <see cref="SharedPointLightSystem"/> is networked, so the light follows with no client code.
    /// </summary>
    private void SetState(Entity<KsMysteryBoxComponent> entity, KsMysteryBoxState state)
    {
        entity.Comp.State = state;
        _pointLightSystem.SetEnabled(entity.Owner, KsSharedMysteryBoxSystem.IsOpen(state));
        Dirty(entity);
    }
}
