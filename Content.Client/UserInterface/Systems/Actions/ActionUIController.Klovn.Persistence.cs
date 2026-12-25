using System.Linq;
using Content.Client._KS14.Actions;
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
///     How the bar follows it is in <c>ActionUIController.Klovn.Contents.cs</c>.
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
    ///     The layout last loaded or saved, which says where an action goes when it is gained.
    /// </summary>
    private KsActionBarConfiguration? _savedActionConfiguration;

    /// <summary>
    ///     Whether the file is there but couldn't be read, perhaps only for now, so writing would lose what it holds.
    /// </summary>
    private bool _actionLayoutUnreadable;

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
        if (_actionLayoutPersistenceEnabled)
            LoadSavedActionConfiguration();

        RebuildActionBar();
    }

    /// <summary>
    ///     Empties the bar. Everything the player holds then counts as gained at the end of the frame, which puts it
    ///         together from the saved layout.
    /// </summary>
    private void RebuildActionBar()
    {
        ResetActionFolders();
        _actions.Clear();
        _actionIdentities.Clear();
        QueueActionBarUpdate();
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
        _actionIdentities.Clear();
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
        _actionLayoutUnreadable = false;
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
        // Left for RetryUnreadableActionLayout: the bar wasn't put together from that file, so it can't replace it.
        if (!_actionConfigurationDirty || _actionLayoutUnreadable)
            return;

        _actionConfigurationDirty = false;
        SaveActionConfiguration();
    }

    /// <summary>
    ///     Once something changed on a bar whose file couldn't be read, tries the file again. If it can be read now, the bar
    ///         is put together from it, without that change: what the file holds is worth more.
    /// </summary>
    private void RetryUnreadableActionLayout()
    {
        if (!_actionLayoutUnreadable || !_actionConfigurationDirty || _menuDragHelper.IsDragging)
            return;

        LoadSavedActionConfiguration();
        if (!_actionLayoutUnreadable && _savedActionConfiguration == null)
            return; // nothing in it to use, so the bar as it is gets saved

        _actionConfigurationDirty = false;
        if (!_actionLayoutUnreadable)
            RebuildActionBar();
    }

    private void SaveActionConfiguration()
    {
        if (!_actionLayoutPersistenceEnabled || !_hasLinkedActionSet || _actionsSystem == null)
            return;

        try
        {
            SyncOpenActionFolder();
            var live = new KsActionBarConfiguration
            {
                Entries = DescribeActionBar().Where(entry => entry != UnsavedEntry).ToList(),
                KnownActions = _actionIdentities.Identities.ToList(),
            };

            _savedActionConfiguration = _savedActionConfiguration is { } previous
                ? KsActionBarLayoutMerger.Merge(live, previous)
                : live;
            _layoutStore?.Save(_savedActionConfiguration, live, (_rootFolderActions ?? _actions).Count);
        }
        catch (Exception exception)
        {
            // The whole exception, not just its message: this runs on the UI thread and swallows whatever
            // it catches, so without a stack trace a failure here names no frame at all.
            Log.Warning($"Could not save the action bar configuration: {exception}");
        }
    }

    /// <summary>
    ///     Reads the file. If there is none this build can use, the layout stays as it is.
    /// </summary>
    private void LoadSavedActionConfiguration()
    {
        _actionLayoutUnreadable = false;
        try
        {
            if (_layoutStore?.TryLoad(out var configuration) == true)
                _savedActionConfiguration = configuration;
        }
        catch (Exception exception)
        {
            _actionLayoutUnreadable = true;
            Log.Warning($"Could not read the action bar configuration: {exception}");
        }
    }
}
