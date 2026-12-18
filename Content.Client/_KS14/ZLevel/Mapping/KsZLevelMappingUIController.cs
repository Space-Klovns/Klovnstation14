using Content.Client.Administration.Managers;
using Content.Client.Mapping;
using Content.Shared._KS14.Input;
using Content.Shared.Administration;
using Content.Shared.Parallax;
using Content.Shared._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Mapping;
using Robust.Client.Console;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Input.Binding;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     Drives <see cref="KsZLevelMappingWindow"/>: lists the stack the mapper is on, sends what they ask for, and runs
///         the save choice and the level up and down keys. Refreshes when a z-level's state arrives or the mapper changes
///         map, never on a timer. Works in the mapping editor and in an ordinary round alike: the window opens from the
///         editor's button or the <c>zlevel_mappingwindow</c> command, and the keys work in both.
/// </summary>
public sealed partial class KsZLevelMappingUIController : UIController, IOnSystemChanged<KsZLevelSystem>
{
    [Dependency] private IClientAdminManager _adminManager = default!;
    [Dependency] private IClientConsoleHost _consoleHost = default!;
    [Dependency] private IEntityNetworkManager _entityNetwork = default!;
    [Dependency] private MappingManager _mappingManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    [UISystemDependency] private KsZLevelSystem _zLevelSystem = default!;
    [UISystemDependency] private MapSystem _mapSystem = default!;
    [UISystemDependency] private TransformSystem _transformSystem = default!;
    [UISystemDependency] private KsZLevelGhostPreviewSystem? _ghostPreviewSystem = default; // null while no game is running

    private KsZLevelMappingWindow? _window;
    private KsZLevelMappingSaveChoiceWindow? _saveChoiceWindow;
    private readonly List<Entity<KsZLevelComponent>> _stackScratch = [];
    private readonly List<KsZLevelMappingLevel> _levelScratch = [];

    private bool _dirty;
    private EntityUid? _shownMap;


    /// <summary>
    ///     Subscribes each time the entity systems start, not once: the client clears the event bus whenever its entity
    ///         world shuts down, as on a reconnect, and a subscription made at startup is gone after the first.
    /// </summary>
    public void OnSystemLoaded(KsZLevelSystem system)
    {
        SubscribeLocalEvent<KsZLevelStackChangedEvent>(OnStackChanged);
        _dirty = true;

        // In every state with a game, not only the mapping editor: a mapper can build a stack in a running round too.
        //      A player with no level there, or without the permission, gets nothing from them.
        CommandBinds.Builder
            .Bind(KsKeyFunctions.MappingLevelUp, InputCmdHandler.FromDelegate(_ => StepLevel(up: true)))
            .Bind(KsKeyFunctions.MappingLevelDown, InputCmdHandler.FromDelegate(_ => StepLevel(up: false)))
            .Register<KsZLevelMappingUIController>();
    }

    public void OnSystemUnloaded(KsZLevelSystem system)
    {
        CommandBinds.Unregister<KsZLevelMappingUIController>();
    }

    private void OnStackChanged(ref KsZLevelStackChangedEvent args)
    {
        _dirty = true;
    }

    /// <summary>
    ///     The window, once it has been opened.
    /// </summary>
    public KsZLevelMappingWindow? Window => _window;

    public bool IsWindowOpen => _window is { IsOpen: true };

    public void ToggleWindow()
    {
        EnsureWindow();

        if (_window!.IsOpen)
        {
            _window.Close();
            return;
        }

        OpenWindow();
    }

    /// <summary>
    ///     Opens the window, or brings it to the front if it is open.
    /// </summary>
    public void OpenWindow()
    {
        EnsureWindow();

        if (_window!.IsOpen)
        {
            _window.MoveToFront();
            return;
        }

        _window.OpenCentered();
        ShowGhostPreview();
        Refresh();
    }

    /// <summary>
    ///     Closes what this controller opened, as the mapping screen goes away.
    /// </summary>
    public void Reset()
    {
        // The preview is a mapping tool: it ends with mapping, and is off again when mapping next starts.
        _ghostPreviewSystem?.SetEnabled(false);
        ShowGhostPreview();

        _window?.Close();
        _saveChoiceWindow?.Close();
        _saveChoiceWindow = null;
    }

    private void EnsureWindow()
    {
        if (_window is { Disposed: false })
            return;

        _window = new KsZLevelMappingWindow();
        _window.Requested += request => _entityNetwork.SendSystemNetworkMessage(request);
        _window.LinkRequested += OnLinkRequested;
        _window.LevelStepRequested += up => StepLevel(up);
        _window.SaveStackRequested += OnSaveStackRequested;
        _window.LoadStackRequested += OnLoadStackRequested;
        _window.GhostLevelsToggled += enabled => _ghostPreviewSystem?.SetEnabled(enabled);
        _window.GhostOpacityChanged += opacity => _ghostPreviewSystem?.SetOpacity(opacity);
    }

    /// <summary>
    ///     Puts the preview's settings, as the system holds them, into the window.
    /// </summary>
    private void ShowGhostPreview()
    {
        if (_ghostPreviewSystem != null)
            _window?.SetGhostLevels(_ghostPreviewSystem.Enabled, _ghostPreviewSystem.Opacity);
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (_window is not { IsOpen: true })
            return;

        // The server refuses a request from anyone without these, so the window shows them what they can't do.
        _window.SetPermissions(_adminManager.HasFlag(AdminFlags.Mapping), _adminManager.HasFlag(AdminFlags.Host));

        // Moving to another level is the mapper's own entity changing map, which no state of a z-level announces.
        if (GetLocalMap() != _shownMap)
            _dirty = true;

        // Not while the mapper is typing a depth: that row would be rebuilt under them. Once they leave it, the depth
        //      is sent and the rows catch up.
        if (_dirty && !_window.IsEditingLevel(UIManager.KeyboardFocused))
            Refresh();
    }

    private EntityUid? GetLocalMap()
    {
        return _playerManager.LocalEntity is { } uid ? _transformSystem.GetMap(uid) : null;
    }

    private void Refresh()
    {
        _dirty = false;
        _shownMap = GetLocalMap();
        _levelScratch.Clear();

        if (_shownMap is { } mapUid)
        {
            if (_zLevelSystem.TryGetStack(mapUid, _stackScratch))
            {
                var inStack = _stackScratch.Count > 1;

                // The window lists top to bottom, the stack is bottom to top.
                for (var i = _stackScratch.Count - 1; i >= 0; i--)
                {
                    var level = _stackScratch[i];
                    _levelScratch.Add(MakeLevel(level.Owner, level.Comp.Depth, current: level.Owner == mapUid, inStack, isZLevel: true,
                        hasBackdrop: HasBackdrop(level.Owner)));
                }
            }
            else
            {
                _levelScratch.Add(MakeLevel(mapUid, depth: 0f, current: true, inStack: false, isZLevel: false,
                    hasBackdrop: HasBackdrop(mapUid)));
            }
        }

        _window?.SetLevels(_levelScratch);
    }

    /// <summary>
    ///     Whether the map draws a space backdrop: a map with no parallax of its own draws the default one.
    /// </summary>
    private bool HasBackdrop(EntityUid mapUid)
    {
        return !EntityManager.TryGetComponent<ParallaxComponent>(mapUid, out var parallaxComponent) ||
               parallaxComponent.Parallax != KsZLevelSystem.NoParallax;
    }

    private KsZLevelMappingLevel MakeLevel(EntityUid mapUid, float depth, bool current, bool inStack, bool isZLevel, bool hasBackdrop)
    {
        var mapId = EntityManager.GetComponent<MapComponent>(mapUid).MapId;
        return new KsZLevelMappingLevel(
            EntityManager.GetNetEntity(mapUid),
            (int)mapId,
            EntityManager.GetComponent<MetaDataComponent>(mapUid).EntityName,
            depth,
            current,
            inStack,
            isZLevel,
            hasBackdrop);
    }

    /// <summary>
    ///     Jumps the mapper one level up or down, if the map they are on has one there.
    /// </summary>
    public bool StepLevel(bool up)
    {
        if (GetLocalMap() is not { } mapUid ||
            !_zLevelSystem.TryGetAdjacentZLevel(mapUid, up, out var adjacentEntity))
        {
            return false;
        }

        _entityNetwork.SendSystemNetworkMessage(new KsZLevelMappingJumpEvent(EntityManager.GetNetEntity(adjacentEntity.Value.Owner)));
        return true;
    }

    private void OnLinkRequested(string mapIdText, bool above)
    {
        if (GetLocalMap() is not { } mapUid)
            return;

        if (!int.TryParse(mapIdText.Trim(), out var mapIdNumber) ||
            !_mapSystem.TryGetMap(new MapId(mapIdNumber), out var otherUid) ||
            otherUid == mapUid)
        {
            _window?.SetStatus(Loc.GetString("ks-zlevel-mapping-link-invalid"));
            return;
        }

        _window?.SetStatus(null);
        _entityNetwork.SendSystemNetworkMessage(new KsZLevelMappingLinkLevelEvent(
            EntityManager.GetNetEntity(mapUid),
            EntityManager.GetNetEntity(otherUid.Value),
            above));
    }

    private void OnLoadStackRequested(string path)
    {
        path = path.Trim();

        // The path goes into a command line, so one that could end its quoting is refused.
        if (path.Length == 0 || path.Contains('"'))
        {
            _window?.SetStatus(Loc.GetString("ks-zlevel-mapping-load-invalid"));
            return;
        }

        _window?.SetStatus(null);
        _consoleHost.ExecuteCommand($"zlevel_loadstack \"{path}\"");
    }

    private async void OnSaveStackRequested()
    {
        await _mappingManager.SaveStack();
    }

    /// <summary>
    ///     If the mapper's map is in a stack of more than one, asks whether to save it alone or with the stack.
    /// </summary>
    /// <returns>Whether it asked, so the caller has nothing more to do.</returns>
    public bool TryAskSaveChoice()
    {
        if (GetLocalMap() is not { } mapUid ||
            !_zLevelSystem.TryGetStack(mapUid, _stackScratch) ||
            _stackScratch.Count < 2)
        {
            return false;
        }

        _saveChoiceWindow?.Close();
        _saveChoiceWindow = new KsZLevelMappingSaveChoiceWindow(_stackScratch.Count);
        _saveChoiceWindow.Chosen += async thisLevel =>
        {
            if (thisLevel)
                await _mappingManager.SaveMap();
            else
                await _mappingManager.SaveStack();
        };
        _saveChoiceWindow.OpenCentered();
        return true;
    }
}
