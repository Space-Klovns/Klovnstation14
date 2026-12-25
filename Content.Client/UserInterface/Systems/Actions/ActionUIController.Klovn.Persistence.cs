using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;
using Content.Shared.Actions.Components;
using Content.Shared._KS14.CCVar;
using Robust.Client;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;

namespace Content.Client.UserInterface.Systems.Actions;

/// <summary>
///     Remembers where the player put each action, and puts them back there next time.
/// </summary>
/// <remarks>
///     Actions are matched across sessions by (action prototype, providing item prototype, occurrence)
///         rather than by uid, because uids do not survive a reconnect.
///     An action recorded in <see cref="KsActionBarConfiguration.KnownActions"/> but absent from
///         <see cref="KsActionBarConfiguration.Entries"/> was taken off the bar on purpose, so it stays
///         off. Anything the saved layout has never seen auto-populates as usual.
///     An action that isn't held leaves no empty slot on the bar, but keeps its place in the file
///         (<see cref="KsActionBarLayoutMerger"/>), so it goes back there once it is held again.
///     Known limitation: the layout is one file per client install, scoped to neither server nor
///         character. The engine offers no stable server identity to key it on - <c>ServerInfo</c> only
///         carries a mutable display name - and keying it on a character name would break on a rename.
/// </remarks>
public sealed partial class ActionUIController
{
    [Dependency] private IBaseClient _baseClient = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;

    private bool _hasLinkedActionSet;
    private bool _isLeavingServer;
    private bool _actionFoldersEnabled = true;
    private bool _actionLayoutPersistenceEnabled = true;

    /// <summary>
    ///     Set when something changed the layout, cleared once it has been written out.
    /// </summary>
    /// <remarks>
    ///     Exists so that equipping an item which grants several actions writes the file once at the end
    ///         of the frame instead of once per action, synchronously, on the UI thread.
    /// </remarks>
    private bool _actionConfigurationDirty;

    private KsActionBarLayoutStore? _layoutStore;

    /// <summary>
    ///     The layout last loaded or saved. The bar follows it as actions come and go, unless the player has changed
    ///         something that isn't saved yet (<see cref="_actionConfigurationDirty"/>).
    /// </summary>
    private KsActionBarConfiguration? _savedActionConfiguration;
    private HashSet<KsActionBarKey>? _lastAppliedActionIdentities;
    private HashSet<EntityUid>? _lastAppliedActionUids;

    private void InitializeActionConfigurationPersistence()
    {
        _layoutStore = new KsActionBarLayoutStore(_resourceManager.UserData, Log);
        _baseClient.PlayerLeaveServer += OnPlayerLeaveServer;
        _configurationManager.OnValueChanged(
            KsCCVars.ActionFoldersEnabled,
            OnActionFoldersEnabledChanged,
            invokeImmediately: true);
        _configurationManager.OnValueChanged(
            KsCCVars.ActionLayoutPersistenceEnabled,
            OnActionLayoutPersistenceEnabledChanged,
            invokeImmediately: true);
    }

    private void OnPlayerLeaveServer(object? sender, PlayerEventArgs args)
    {
        _isLeavingServer = true;
    }

    private void BeginLinkedActionConfiguration()
    {
        _hasLinkedActionSet = true;
        _isLeavingServer = false;
        _actionConfigurationDirty = false;
        _savedActionConfiguration = null;
        _lastAppliedActionIdentities = null;
        _lastAppliedActionUids = null;
        TryRestoreActionConfiguration();
    }

    /// <summary>
    ///     Flushes anything still unsaved, then forgets the action set that was linked.
    /// </summary>
    private void EndLinkedActionConfiguration()
    {
        FlushPendingActionConfigurationSave();

        _hasLinkedActionSet = false;
        _isLeavingServer = false;
        _actionConfigurationDirty = false;
        _savedActionConfiguration = null;
        _lastAppliedActionIdentities = null;
        _lastAppliedActionUids = null;
    }

    private void OnActionFoldersEnabledChanged(bool enabled)
    {
        _actionFoldersEnabled = enabled;
        if (enabled || !_hasLinkedActionSet)
            return;

        FlattenActionFolders();
        RefreshActionBar();
        SaveActionConfigurationAfterChange();
    }

    private void OnActionLayoutPersistenceEnabledChanged(bool enabled)
    {
        _actionLayoutPersistenceEnabled = enabled;
        _savedActionConfiguration = null;
        if (!enabled || !_hasLinkedActionSet)
            return;

        // The bar on screen is the one to keep, but what the file has of actions that aren't held is kept too.
        LoadSavedActionConfiguration();
        SaveActionConfigurationAfterChange();
    }

    /// <summary>
    ///     Marks the layout as needing a write. The write itself happens at the end of the frame.
    /// </summary>
    private void SaveActionConfigurationAfterChange()
    {
        if (_isLeavingServer || !_actionLayoutPersistenceEnabled)
            return;

        _actionConfigurationDirty = true;
    }

    /// <summary>
    ///     Writes the layout out if anything has changed since the last write.
    /// </summary>
    private void FlushPendingActionConfigurationSave()
    {
        if (!_actionConfigurationDirty)
            return;

        _actionConfigurationDirty = false;
        SaveActionConfiguration();
    }

    private void SaveActionConfiguration()
    {
        if (!_actionLayoutPersistenceEnabled || !_hasLinkedActionSet || _actionsSystem == null)
            return;

        try
        {
            SyncOpenActionFolder();
            var identities = BuildActionIdentityMap();
            var rootActions = _rootFolderActions ?? _actions;
            var live = BuildLiveActionConfiguration(rootActions, identities);

            _savedActionConfiguration = _savedActionConfiguration is { } previous
                ? KsActionBarLayoutMerger.Merge(live, previous)
                : live;
            MarkActionConfigurationApplied(identities);
            _layoutStore?.Save(_savedActionConfiguration, live, rootActions.Count);
        }
        catch (Exception exception)
        {
            // The whole exception, not just its message: this runs on the UI thread and swallows whatever
            // it catches, so without a stack trace a failure here names no frame at all.
            Log.Warning($"Could not save the action bar configuration: {exception}");
        }
    }

    /// <summary>
    ///     The bar as it is now, as a layout. Empty slots are entries too, so what comes after one keeps its key.
    /// </summary>
    private KsActionBarConfiguration BuildLiveActionConfiguration(
        List<EntityUid?> rootActions,
        Dictionary<EntityUid, KsSavedActionIdentity> identities)
    {
        var configuration = new KsActionBarConfiguration
        {
            KnownActions = identities.Values.ToList(),
        };

        foreach (var actionUid in rootActions)
        {
            if (actionUid is not { } uid)
            {
                configuration.Entries.Add(new KsActionBarConfigurationEntry());
                continue;
            }

            if (EntityManager.TryGetComponent<KsActionFolderComponent>(uid, out var folder))
            {
                var members = new List<KsSavedActionIdentity>();
                foreach (var memberUid in folder.Actions)
                {
                    if (identities.TryGetValue(memberUid, out var memberIdentity))
                        members.Add(memberIdentity);
                }

                if (members.Count > 0)
                    configuration.Entries.Add(new KsActionBarConfigurationEntry { Folder = members });

                continue;
            }

            if (identities.TryGetValue(uid, out var identity))
                configuration.Entries.Add(new KsActionBarConfigurationEntry { Action = identity });
        }

        return configuration;
    }

    private void TryRestoreActionConfiguration()
    {
        if (!_actionLayoutPersistenceEnabled || _actionsSystem == null)
            return;

        try
        {
            LoadSavedActionConfiguration();
            TryApplySavedActionConfiguration();
        }
        catch (Exception exception)
        {
            Log.Warning($"Could not restore the action bar configuration: {exception}");
        }
    }

    private void LoadSavedActionConfiguration()
    {
        if (_layoutStore?.TryLoad(out var configuration) == true)
            _savedActionConfiguration = configuration;
    }

    /// <summary>
    ///     Re-applies the saved layout, if the bar is following one and the live action set has moved on since it was
    ///         last applied.
    /// </summary>
    /// <returns>Whether the bar is following a saved layout.</returns>
    private bool TryApplySavedActionConfiguration()
    {
        if (_savedActionConfiguration == null || _actionConfigurationDirty)
            return false;

        var identities = BuildActionIdentityMap();
        if (_lastAppliedActionUids?.SetEquals(GetClientActionUids()) != true ||
            _lastAppliedActionIdentities?.SetEquals(identities.Values.Select(KsActionBarIdentity.ToKey)) != true)
        {
            ApplyActionConfiguration(_savedActionConfiguration, identities);
            MarkActionConfigurationApplied(identities);
        }

        return true;
    }

    /// <summary>
    ///     Notes that the bar and the saved layout agree for the action set the player has now.
    /// </summary>
    private void MarkActionConfigurationApplied(Dictionary<EntityUid, KsSavedActionIdentity> identities)
    {
        _lastAppliedActionUids = GetClientActionUids();
        _lastAppliedActionIdentities = identities.Values.Select(KsActionBarIdentity.ToKey).ToHashSet();
    }

    private HashSet<EntityUid> GetClientActionUids()
    {
        return _actionsSystem?.GetClientActions().Select(action => action.Owner).ToHashSet() ?? [];
    }

    /// <summary>
    ///     Rebuilds the whole bar from a saved layout.
    /// </summary>
    /// <param name="identities">
    ///     Identity map for the live action set, built by the caller so it is not built twice per apply.
    /// </param>
    private void ApplyActionConfiguration(
        KsActionBarConfiguration configuration,
        Dictionary<EntityUid, KsSavedActionIdentity> identities)
    {
        if (_actionsSystem == null)
            return;

        ResetActionFolders();
        var assigned = new HashSet<EntityUid>();
        var held = identities.Values.Select(KsActionBarIdentity.ToKey).ToHashSet();

        _actions.Clear();
        for (var index = 0; index < configuration.Entries.Count; index++)
        {
            var entry = configuration.Entries[index];
            if (entry.IsGap)
            {
                if (KsActionBarLayoutMerger.IsGapShown(configuration.Entries, index, held))
                    _actions.Add(null);

                continue;
            }

            if (entry.Action != null &&
                TryResolveSavedAction(entry.Action, identities, assigned, out var actionUid))
            {
                _actions.Add(actionUid);
                continue;
            }

            if (entry.Folder == null)
                continue;

            var members = new List<EntityUid>();
            foreach (var savedMember in entry.Folder)
            {
                if (TryResolveSavedAction(savedMember, identities, assigned, out var memberUid))
                {
                    members.Add(memberUid);
                }
            }

            if (members.Count == 0)
                continue;

            if (!_actionFoldersEnabled)
            {
                _actions.AddRange(members.Cast<EntityUid?>());
                continue;
            }

            var folderUid = CreateFolderAction(isExit: false, members[0]);
            EntityManager.GetComponent<KsActionFolderComponent>(folderUid).Actions.AddRange(members);
            _actions.Add(folderUid);
        }

        // New and non-persistable actions should still auto-populate in the normal deterministic order. Actions
        // which existed when the layout was saved but were intentionally removed remain absent.
        var currentActions = _actionsSystem.GetClientActions().ToList();
        currentActions.Sort(Content.Client.Actions.ActionsSystem.ActionComparer);
        foreach (var action in currentActions)
        {
            if (assigned.Contains(action.Owner) || !action.Comp.AutoPopulate)
                continue;

            if (identities.TryGetValue(action.Owner, out var identity) &&
                configuration.KnownActions.Any(saved => KsActionBarIdentity.MatchesSaved(saved, identity)))
            {
                continue;
            }

            _actions.Add(action.Owner);
        }
    }

    /// <summary>
    ///     Finds the live action matching a saved identity, skipping ones already claimed by an earlier
    ///         entry.
    /// </summary>
    private static bool TryResolveSavedAction(
        KsSavedActionIdentity saved,
        Dictionary<EntityUid, KsSavedActionIdentity> current,
        HashSet<EntityUid> assigned,
        out EntityUid actionUid)
    {
        // Provider identity is part of the key so an earlier item action cannot occupy an intrinsic action's slot.
        foreach (var (uid, identity) in current)
        {
            if (!assigned.Contains(uid) && KsActionBarIdentity.ToKey(identity) == KsActionBarIdentity.ToKey(saved))
            {
                assigned.Add(uid);
                actionUid = uid;
                return true;
            }
        }

        actionUid = default;
        return false;
    }

    /// <summary>
    ///     Builds the cross-session identity of every action the local player currently has.
    /// </summary>
    /// <remarks>
    ///     Iterated in <see cref="Content.Client.Actions.ActionsSystem.ActionComparer"/> order rather
    ///         than in enumeration order: <c>Occurrence</c> disambiguates otherwise identical actions by
    ///         position, so an unstable order would swap two identical items' slots between sessions.
    /// </remarks>
    private Dictionary<EntityUid, KsSavedActionIdentity> BuildActionIdentityMap()
    {
        var result = new Dictionary<EntityUid, KsSavedActionIdentity>();
        if (_actionsSystem == null)
            return result;

        var sortedActions = _actionsSystem.GetClientActions().ToList();
        sortedActions.Sort(Content.Client.Actions.ActionsSystem.ActionComparer);

        var occurrences = new Dictionary<(string ActionPrototype, string? ProviderPrototype), int>();
        foreach (var action in sortedActions)
        {
            if (!EntityManager.TryGetComponent<MetaDataComponent>(action.Owner, out var actionMetadata) ||
                actionMetadata.EntityPrototype?.ID is not { } actionPrototype)
            {
                continue;
            }

            string? providerPrototype = null;
            // AttachedEntity can still be null while the initial replicated action set is being assembled.
            // GetClientActions() is already scoped to the local player, so use that stable owner when deciding
            // whether Container is an external provider. Otherwise innate actions are temporarily keyed as if
            // the player's prototype provided them and miss their saved slots.
            if (action.Comp.Container is { } provider && provider != _playerManager.LocalEntity &&
                EntityManager.TryGetComponent<MetaDataComponent>(provider, out var providerMetadata))
            {
                providerPrototype = providerMetadata.EntityPrototype?.ID;
            }

            var baseIdentity = (actionPrototype, providerPrototype);
            occurrences.TryGetValue(baseIdentity, out var occurrence);
            occurrences[baseIdentity] = occurrence + 1;
            result[action.Owner] = new KsSavedActionIdentity
            {
                ActionPrototype = actionPrototype,
                ProviderPrototype = providerPrototype,
                Occurrence = occurrence,
            };
        }

        return result;
    }
}
