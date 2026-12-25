using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;
using Content.Shared.Actions.Components;

namespace Content.Client.UserInterface.Systems.Actions;

/// <summary>
///     Keeps what is on the bar in step with what the player holds, one action at a time.
/// </summary>
/// <remarks>
///     An action gained goes to its saved place, or to the end if it has none, and one lost is taken out; the rest keep
///         their order, and an open folder stays open. Only a newly linked body's bar is put together from nothing.
///     Done once at the end of a frame. By then a whole server state is in, so what provides an action is known, and an
///         action that prediction took away and gave back in between was never gone.
/// </remarks>
public sealed partial class ActionUIController
{
    /// <summary>
    ///     Stands for an action that can't be saved, so that its slot doesn't pass for an empty one.
    /// </summary>
    private static readonly KsActionBarConfigurationEntry UnsavedEntry = new() { Action = new KsSavedActionIdentity() };

    private readonly KsActionIdentityTracker _actionIdentities = new();
    private bool _actionBarUpdateQueued;

    private void QueueActionBarUpdate()
    {
        _actionBarUpdateQueued = true;
    }

    /// <summary>
    ///     Does what this frame left to do: updates the bar if anything about the player's actions changed, and saves it
    ///         if anything about it did.
    /// </summary>
    /// <remarks>
    ///     Not updated in mid-drag: what is dragged is the button, which would hold another action once its slot moved. A new
    ///         bar has nothing to move yet, and doesn't wait.
    /// </remarks>
    private void UpdateActionBar()
    {
        RetryUnreadableActionLayout();

        if (_actionBarUpdateQueued && _hasLinkedActionSet && !(_menuDragHelper.IsDragging && _actionIdentities.Identities.Any()))
        {
            _actionBarUpdateQueued = false;
            UpdateActionBarContents();
            RefreshActionBar();
        }

        FlushPendingActionConfigurationSave();
    }

    private void UpdateActionBarContents()
    {
        var held = GetHeldActions();
        if (!_actionIdentities.IsOutdated(held))
            return;

        // The player changed the bar as it was before this, so that is what has to be saved.
        FlushPendingActionConfigurationSave();

        var changes = _actionIdentities.Update(held, _savedActionConfiguration?.Entries ?? []);
        foreach (var actionUid in changes.Lost)
        {
            RemoveActionFromBar(actionUid);
        }

        foreach (var actionUid in changes.Reidentified)
        {
            if (IsKnownAction(actionUid))
                RemoveActionFromBar(actionUid);
        }

        foreach (var actionUid in changes.Reidentified.Concat(changes.Gained))
        {
            AddActionToBar(actionUid);
        }
    }

    /// <summary>
    ///     Every action the player holds, in the order a bar with no saved layout has.
    /// </summary>
    private List<KsHeldAction> GetHeldActions()
    {
        var held = new List<KsHeldAction>();
        if (_actionsSystem == null)
            return held;

        var actions = _actionsSystem.GetClientActions().ToList();
        actions.Sort(Content.Client.Actions.ActionsSystem.ActionComparer);
        foreach (var action in actions)
        {
            // GetClientActions() is already scoped to the local player, so that decides whether Container is an external
            // provider: AttachedEntity can still be null while the initial replicated action set is being assembled.
            var provider = action.Comp.Container;
            var isProviderKnown = EntityManager.TryGetComponent<MetaDataComponent>(provider, out var providerMetadata);
            // Without a prototype to save it by, an unsaved action gets no identity: it is never saved, and joins at the end.
            var actionPrototype = IsUnsavedAction(action.Owner)
                ? null
                : EntityManager.GetComponent<MetaDataComponent>(action.Owner).EntityPrototype?.ID;
            held.Add(new KsHeldAction(
                action.Owner,
                actionPrototype,
                provider == _playerManager.LocalEntity ? null : providerMetadata?.EntityPrototype?.ID,
                isProviderKnown));
        }

        return held;
    }

    private bool IsKnownAction(EntityUid actionUid)
    {
        return _actionIdentities.GetIdentity(actionUid) is { } identity &&
               _savedActionConfiguration?.KnownActions.Any(saved => KsActionBarIdentity.MatchesSaved(saved, identity)) == true;
    }

    /// <summary>
    ///     Puts an action where the saved layout has it, if it isn't on the bar. One that layout knows but doesn't place was
    ///         taken off on purpose, and stays off. One it doesn't know goes to the end, and is saved there.
    /// </summary>
    private void AddActionToBar(EntityUid actionUid)
    {
        if (!IsKnownAction(actionUid))
        {
            if (_actionsSystem?.GetAction(actionUid) is { Comp.AutoPopulate: true })
                AddActionToRoot(actionUid);

            SaveActionConfigurationAfterChange();
            return;
        }

        if (ContainsAssignedAction(actionUid))
            return;

        var key = KsActionBarIdentity.ToKey(_actionIdentities.GetIdentity(actionUid)!);
        var saved = _savedActionConfiguration!.Entries;
        if (!_actionFoldersEnabled)
            saved = KsActionBarPlacer.WithoutFolders(saved);

        for (var index = 0; index < saved.Count; index++)
        {
            if (saved[index].GetActions().Any(action => KsActionBarIdentity.ToKey(action) == key))
                PlaceAction(actionUid, KsActionBarPlacer.FindPlace(saved, index, key, DescribeActionBar()));
        }
    }

    private void PlaceAction(EntityUid actionUid, KsActionBarPlacement placement)
    {
        var rootActions = _rootFolderActions ?? _actions;
        if (placement.Member is { } member)
        {
            var folderUid = rootActions[placement.Slot]!.Value;
            var folderComponent = EntityManager.GetComponent<KsActionFolderComponent>(folderUid);
            if (!folderComponent.Actions.Contains(actionUid))
                folderComponent.Actions.Insert(member, actionUid);

            if (folderUid == _openActionFolder)
                ShowOpenActionFolder(folderComponent);

            return;
        }

        var slotUid = actionUid;
        if (placement.IsNewFolder)
        {
            slotUid = CreateFolderAction(isExit: false);
            EntityManager.GetComponent<KsActionFolderComponent>(slotUid).Actions.Add(actionUid);
        }

        rootActions.InsertRange(placement.Slot, Enumerable.Repeat<EntityUid?>(null, placement.GapsAfter));
        rootActions.Insert(placement.Slot, slotUid);
        rootActions.InsertRange(placement.Slot, Enumerable.Repeat<EntityUid?>(null, placement.GapsBefore));
    }

    /// <summary>
    ///     Takes an action off the bar and out of every folder, with the empty slots that go with it. A folder left empty
    ///         goes too, closed first if it is the open one.
    /// </summary>
    private void RemoveActionFromBar(EntityUid actionUid)
    {
        var emptiedFolderUids = new List<EntityUid>();
        foreach (var rootActionUid in _rootFolderActions ?? _actions)
        {
            if (rootActionUid is not { } folderUid ||
                !EntityManager.TryGetComponent<KsActionFolderComponent>(folderUid, out var folderComponent) ||
                folderComponent.Actions.RemoveAll(uid => uid == actionUid) == 0)
            {
                continue;
            }

            if (folderComponent.Actions.Count == 0)
                emptiedFolderUids.Add(folderUid);
            else if (folderUid == _openActionFolder)
                ShowOpenActionFolder(folderComponent);
        }

        if (_openActionFolder is { } openFolderUid && emptiedFolderUids.Contains(openFolderUid))
            ExitActionFolder();

        var rootActions = _rootFolderActions ?? _actions;
        for (var index = rootActions.Count - 1; index >= 0; index--)
        {
            if (rootActions[index] is not { } uid || uid != actionUid && !emptiedFolderUids.Contains(uid))
                continue;

            var (start, count) = KsActionBarPlacer.GetSlotsLostWith(DescribeActionBar(), index);
            rootActions.RemoveRange(start, count);
            index = start;
        }

        foreach (var folderUid in emptiedFolderUids)
        {
            EntityManager.DeleteEntity(folderUid);
        }
    }

    /// <summary>
    ///     What is in each slot of the root bar. A slot whose action can't be saved is <see cref="UnsavedEntry"/>.
    /// </summary>
    private List<KsActionBarConfigurationEntry> DescribeActionBar()
    {
        return (_rootFolderActions ?? _actions).Select(DescribeSlot).ToList();
    }

    private KsActionBarConfigurationEntry DescribeSlot(EntityUid? slot)
    {
        if (slot is not { } uid)
            return new KsActionBarConfigurationEntry();

        if (!EntityManager.TryGetComponent<KsActionFolderComponent>(uid, out var folderComponent))
        {
            return _actionIdentities.GetIdentity(uid) is { } identity
                ? new KsActionBarConfigurationEntry { Action = identity }
                : UnsavedEntry;
        }

        var members = folderComponent.Actions.Select(_actionIdentities.GetIdentity).OfType<KsSavedActionIdentity>().ToList();
        return members.Count > 0 ? new KsActionBarConfigurationEntry { Folder = members } : UnsavedEntry;
    }
}
