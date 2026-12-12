using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.SalvageTablet;

/// <summary>
///     Runs the salvage tablets and the accounts behind them: logging in, dealing, tracking and dropping tasks, counting
///         progress, and paying out mining points and reputation.
///
///     Whatever sees a task's objective happen reports it here with <see cref="Advance"/>.
/// </summary>
public sealed partial class KsSalvageTabletSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedIdCardSystem _idCardSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private UserInterfaceSystem _userInterfaceSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SupplyPodSystem _supplyPodSystem = default!;
    [Dependency] private KsMaterialRequestSystem _materialRequestSystem = default!;
    [Dependency] private EntityQuery<KsMinerAccountComponent> _accountQuery = default!;
    [Dependency] private EntityQuery<AccessComponent> _accessQuery = default!;
    [Dependency] private EntityQuery<IdCardComponent> _idCardQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private EntityQuery<KsSalvageTabletScannedComponent> _scannedQuery = default!;
    [Dependency] private EntityQuery<KsSalvageTabletComponent> _tabletQuery = default!;

    private static readonly TimeSpan ExpiryCheckInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextExpiryCheck;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _gameTiming.CurTime;
        if (curTime < _nextExpiryCheck)
            return;

        _nextExpiryCheck = curTime + ExpiryCheckInterval;

        var accountEnumerator = EntityQueryEnumerator<KsMinerAccountComponent>();
        while (accountEnumerator.MoveNext(out var cardUid, out var accountComponent))
        {
            // Only a tracked task has an end time.
            var failed = accountComponent.Tasks.RemoveAll(task => task.EndTime is { } endTime && curTime >= endTime);
            if (failed > 0)
                Fail((cardUid, accountComponent));

            // A slot a drop left empty is dealt again once the drop cooldown is over.
            var taskCount = accountComponent.Tasks.Count;
            if (failed > 0 || curTime >= accountComponent.NextDropTime)
                FillTasks((cardUid, accountComponent));

            if (failed > 0 || accountComponent.Tasks.Count != taskCount)
                UpdateUis((cardUid, accountComponent));
        }
    }

    /// <summary>
    ///     Logs the tablet in with the ID the user carries. The ID gets an account if it has none.
    /// </summary>
    public bool TryLogin(Entity<KsSalvageTabletComponent> tabletEntity, EntityUid userUid)
    {
        if (!TryFindIdCard(userUid, out var idCardEntity))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-login-no-id"), tabletEntity.Owner, userUid);
            return false;
        }

        if (!_accessQuery.TryComp(idCardEntity.Owner, out var accessComponent) ||
            !accessComponent.Tags.Contains(tabletEntity.Comp.RequiredAccess))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-login-denied"), tabletEntity.Owner, userUid);
            return false;
        }

        var accountComponent = EnsureComp<KsMinerAccountComponent>(idCardEntity.Owner);
        accountComponent.Salvager = userUid;
        accountComponent.RankLadder = tabletEntity.Comp.RankLadder;
        accountComponent.TaskSlots = tabletEntity.Comp.TaskSlots;
        FillTasks((idCardEntity.Owner, accountComponent));

        Unbind(tabletEntity);
        tabletEntity.Comp.BoundCard = idCardEntity.Owner;
        accountComponent.Tablets.Add(tabletEntity.Owner);
        Dirty(tabletEntity);
        UpdateUi(tabletEntity);
        return true;
    }

    /// <summary>
    ///     Takes the tablet off the account it is logged in with, on both sides.
    /// </summary>
    private void Unbind(Entity<KsSalvageTabletComponent> tabletEntity)
    {
        if (tabletEntity.Comp.BoundCard is { } cardUid && _accountQuery.TryComp(cardUid, out var accountComponent))
            accountComponent.Tablets.Remove(tabletEntity.Owner);

        tabletEntity.Comp.BoundCard = null;
    }

    /// <summary>
    ///     The ID the user wears or holds. The tablet is in their active hand, so an ID in the other one counts too.
    /// </summary>
    private bool TryFindIdCard(EntityUid userUid, out Entity<IdCardComponent> idCardEntity)
    {
        if (_idCardSystem.TryFindIdCard(userUid, out idCardEntity))
            return true;

        foreach (var heldUid in _handsSystem.EnumerateHeld(userUid))
        {
            if (_idCardSystem.TryGetIdCard(heldUid, out idCardEntity))
                return true;
        }

        return false;
    }

    public void Logout(Entity<KsSalvageTabletComponent> tabletEntity)
    {
        Unbind(tabletEntity);
        Dirty(tabletEntity);
        UpdateUi(tabletEntity);
    }

    /// <summary>
    ///     Pays mining points into an account.
    /// </summary>
    public void AddPoints(Entity<KsMinerAccountComponent> accountEntity, int points)
    {
        accountEntity.Comp.Points += points;
        UpdateUis(accountEntity);
    }

    /// <summary>
    ///     The rank, counted from zero, of an account.
    /// </summary>
    public int GetRank(Entity<KsMinerAccountComponent> accountEntity)
    {
        return ProtoMan.TryIndex(accountEntity.Comp.RankLadder, out var ladderPrototype)
            ? ladderPrototype.GetRank(accountEntity.Comp.Reputation)
            : 0;
    }

    public bool TryGetAccount(Entity<KsSalvageTabletComponent> tabletEntity, out Entity<KsMinerAccountComponent> accountEntity)
    {
        accountEntity = default;
        if (tabletEntity.Comp.BoundCard is not { } cardUid ||
            !_accountQuery.TryComp(cardUid, out var accountComponent) ||
            accountComponent.LifeStage > ComponentLifeStage.Running)
            return false;

        accountEntity = (cardUid, accountComponent);
        return true;
    }

    /// <summary>
    ///     The mob carrying an item right now, however deep: in a hand, a pocket, a bag, or clipped to an ore bag
    ///         someone holds. Worked out each time rather than stored, so it follows the item when it changes hands.
    /// </summary>
    /// <returns>False when no mob carries it: on the floor, in a locker, or anywhere else an item legitimately is.</returns>
    public bool TryGetHolder(EntityUid itemUid, out EntityUid holderUid)
    {
        holderUid = default;
        var currentUid = itemUid;
        while (_containerSystem.TryGetContainingContainer(currentUid, out var container))
        {
            currentUid = container.Owner;
            if (!_mobStateQuery.HasComp(currentUid))
                continue;

            holderUid = currentUid;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     A tablet saved logged in comes back logged in, so it rejoins its card's set.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnTabletStartup(Entity<KsSalvageTabletComponent> entity, ref ComponentStartup args)
    {
        if (entity.Comp.BoundCard is { } cardUid && _accountQuery.TryComp(cardUid, out var accountComponent))
            accountComponent.Tablets.Add(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnTabletShutdown(Entity<KsSalvageTabletComponent> entity, ref ComponentShutdown args)
    {
        if (entity.Comp.BoundCard is { } cardUid && _accountQuery.TryComp(cardUid, out var accountComponent))
            accountComponent.Tablets.Remove(entity.Owner);
    }

    /// <summary>
    ///     The account is going, with its card or on its own: every tablet logged in with it is logged out, so none
    ///         is left pointing at a card that has no account. Copied first, as logging out edits the set.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAccountShutdown(Entity<KsMinerAccountComponent> entity, ref ComponentShutdown args)
    {
        foreach (var tabletUid in entity.Comp.Tablets.ToArray())
        {
            if (!_tabletQuery.TryComp(tabletUid, out var tabletComponent) || tabletComponent.BoundCard != entity.Owner)
                continue;

            tabletComponent.BoundCard = null;
            if (tabletComponent.LifeStage > ComponentLifeStage.Running)
                continue;

            Dirty(tabletUid, tabletComponent);
            UpdateUi((tabletUid, tabletComponent));
        }

        entity.Comp.Tablets.Clear();
    }

    /// <summary>
    ///     The card's times are absolute, so a pause would otherwise eat into them: every one moves on by however long
    ///         the card was paused, task end times included.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAccountUnpaused(Entity<KsMinerAccountComponent> entity, ref EntityUnpausedEvent args)
    {
        entity.Comp.NextDropTime += args.PausedTime;
        entity.Comp.NextOrderTime += args.PausedTime;
        foreach (var task in entity.Comp.Tasks)
        {
            if (task.EndTime is { } endTime)
                task.EndTime = endTime + args.PausedTime;
        }

        UpdateUis(entity);
    }
}
