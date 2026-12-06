using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Stacks;
using Robust.Client.Player;
using Robust.Shared.Containers;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     Predicts a sale at the hatch: the refusal, or the item gone with its popup and sound. Keeps an open sell window
///         following what it shows, by telling it to refresh when one of those changes: the player's things moving in
///         or out of anything they carry, a loot stamp or stack count on something they carry, the hatch's rate, and
///         their scrip. The window rebuilds once in its next frame, however many arrive.
/// </summary>
public sealed partial class KsRaidSellPointSystem : SharedKsRaidSellPointSystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private SharedUserInterfaceSystem _uiSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [SubscribeLocalEvent]
    private void OnSellPointAfterState(Entity<KsRaidSellPointComponent> sellPoint, ref AfterAutoHandleStateEvent args)
    {
        if (_uiSystem.TryGetOpenUi<KsRaidSellPointBoundUserInterface>(sellPoint.Owner, KsRaidSellPointUiKey.Key, out var bui))
            bui.Refresh();
    }

    [SubscribeLocalEvent]
    private void OnVendorUserAfterState(Entity<CMVendorUserComponent> vendorUser, ref AfterAutoHandleStateEvent args)
    {
        if (vendorUser.Owner == _playerManager.LocalEntity)
            RefreshOpenWindows();
    }

    [SubscribeLocalEvent]
    private void OnLootAfterState(Entity<KsRaidLootComponent> loot, ref AfterAutoHandleStateEvent args)
    {
        RefreshIfCarried(loot.Owner);
    }

    // StackCountChangedEvent is a by-value class event, so no Entity<T> handler (RA0054).
    [SubscribeLocalEvent]
    private void OnLootStackCountChanged(EntityUid uid, KsRaidLootComponent component, StackCountChangedEvent args)
    {
        RefreshIfCarried(uid);
    }

    [SubscribeLocalEvent]
    private void OnEntInserted(EntInsertedIntoContainerMessage args)
    {
        RefreshIfCarried(args.Container.Owner);
    }

    [SubscribeLocalEvent]
    private void OnEntRemoved(EntRemovedFromContainerMessage args)
    {
        RefreshIfCarried(args.Container.Owner);
    }

    /// <summary>
    ///     Refreshes the local player's open sell windows if <paramref name="uid"/> is the player or anything on them.
    ///         Cheapest first: most changes come while no sell window is open.
    /// </summary>
    private void RefreshIfCarried(EntityUid uid)
    {
        if (_playerManager.LocalEntity is not { } playerUid || !HasOpenSellWindow(playerUid))
            return;

        if (uid == playerUid || _transformSystem.ContainsEntity(playerUid, uid))
            RefreshOpenWindows();
    }

    private bool HasOpenSellWindow(EntityUid playerUid)
    {
        foreach (var (_, key) in _uiSystem.GetActorUis(playerUid))
        {
            if (key is KsRaidSellPointUiKey)
                return true;
        }

        return false;
    }

    private void RefreshOpenWindows()
    {
        if (_playerManager.LocalEntity is not { } playerUid)
            return;

        foreach (var (uiOwnerUid, key) in _uiSystem.GetActorUis(playerUid))
        {
            if (key is KsRaidSellPointUiKey
                && _uiSystem.TryGetOpenUi<KsRaidSellPointBoundUserInterface>(uiOwnerUid, key, out var bui))
                bui.Refresh();
        }
    }
}
