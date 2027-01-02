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

public sealed partial class KsSalvageTabletSystem
{
    /// <summary>
    ///     Refreshes every open tablet logged in with the card. The state carries end times rather than time left, so
    ///         nothing needs sending just because time passed: only when something in it changes.
    /// </summary>
    private void UpdateUis(Entity<KsMinerAccountComponent> accountEntity)
    {
        foreach (var tabletUid in accountEntity.Comp.Tablets)
        {
            if (_tabletQuery.TryComp(tabletUid, out var tabletComponent))
                UpdateUi((tabletUid, tabletComponent));
        }
    }

    /// <summary>
    ///     Anything but logging in or out takes the access the tablet asks for, checked on every message rather than
    ///         only at login: a tablet left logged in must not let whoever picks it up spend for its salvager.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnMessageAttempt(Entity<KsSalvageTabletComponent> entity, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.Message is KsSalvageTabletLoginMessage or KsSalvageTabletLogoutMessage)
            return;

        if (!TryFindIdCard(args.Actor, out var idCardEntity) ||
            !_accessQuery.TryComp(idCardEntity.Owner, out var accessComponent) ||
            !accessComponent.Tags.Contains(entity.Comp.RequiredAccess))
        {
            args.Cancel();
            UpdateUi(entity); // the client already shows the task as tracked or dropped
        }
    }

    private void UpdateUi(Entity<KsSalvageTabletComponent> tabletEntity)
    {
        if (!_userInterfaceSystem.IsUiOpen(tabletEntity.Owner, KsSalvageTabletUiKey.Key))
            return;

        var state = new KsSalvageTabletBuiState();
        if (TryGetAccount(tabletEntity, out var accountEntity))
        {
            state.LoggedIn = true;
            state.Points = accountEntity.Comp.Points;
            state.Reputation = accountEntity.Comp.Reputation;
            state.Tasks = [.. accountEntity.Comp.Tasks];
            state.NextDropTime = accountEntity.Comp.NextDropTime;
            state.NextOrderTime = accountEntity.Comp.NextOrderTime;
            _materialRequestSystem.GetSiloReport(state.Materials, alwaysShown: tabletEntity.Comp.ShownMaterials);

            if (accountEntity.Comp.Salvager is { } salvagerUid && !TerminatingOrDeleted(salvagerUid))
                state.Owner = GetNetEntity(salvagerUid);

            if (_idCardQuery.TryComp(accountEntity.Owner, out var idCardComponent))
            {
                state.OwnerName = idCardComponent.FullName ?? string.Empty;
                state.JobTitle = idCardComponent.LocalizedJobTitle ?? string.Empty;
            }
        }

        _userInterfaceSystem.SetUiState(tabletEntity.Owner, KsSalvageTabletUiKey.Key, state);
    }

    // The handlers below take a uid and component rather than an Entity<T>: BUI messages and BoundUIOpenedEvent are
    //      by-value class events, and the engine has an Entity<T> handler only for by-ref ones.

    [SubscribeLocalEvent]
    private void OnUiOpened(EntityUid uid, KsSalvageTabletComponent component, BoundUIOpenedEvent args)
    {
        UpdateUi((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnLoginMessage(EntityUid uid, KsSalvageTabletComponent component, KsSalvageTabletLoginMessage args)
    {
        TryLogin((uid, component), args.Actor);
    }

    [SubscribeLocalEvent]
    private void OnLogoutMessage(EntityUid uid, KsSalvageTabletComponent component, KsSalvageTabletLogoutMessage args)
    {
        Logout((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnTrackTaskMessage(EntityUid uid, KsSalvageTabletComponent component, KsSalvageTabletTrackTaskMessage args)
    {
        // A refusal is answered too: the client shows the task as tracked until it is sent a state.
        if (!TryTrackTask((uid, component), args.Task))
            UpdateUi((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnDropTaskMessage(EntityUid uid, KsSalvageTabletComponent component, KsSalvageTabletDropTaskMessage args)
    {
        if (!TryDropTask((uid, component), args.Task, userUid: args.Actor))
            UpdateUi((uid, component));
    }
}
