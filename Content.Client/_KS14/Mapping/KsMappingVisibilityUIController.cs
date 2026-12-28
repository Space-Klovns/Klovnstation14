// Ported from Eclipsion: https://github.com/eclipsion-team/eclipsion
using Content.Client.Decals;
using Content.Client.Markers;
using Content.Client.Power.Visualizers;
using Content.Client.SubFloor;
using Content.Shared.Atmos.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Tag;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Mapping;

/// <summary>
/// Drives <see cref="KsMappingVisibilityWindow"/>: what each toggle shows or hides, and putting everything back as it
/// was when the window closes.
/// </summary>
/// <remarks>
/// Toggles form groups (<see cref="Groups"/>). A toggle is in effect only while it and every group above it are on;
/// while a group is off its children are disabled and keep their own setting for when it comes back on. Every press
/// re-applies the whole tree, so the order things were toggled in never matters.
/// <para>
/// The client-wide settings (lighting, FOV, shadows, markers, revealing under tiles) can also be changed by commands
/// and the sandbox panel while the window is open. The window follows them: see <see cref="FrameUpdate"/>.
/// </para>
/// </remarks>
public sealed partial class KsMappingVisibilityUIController : UIController
{
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private ILightManager _lightManager = default!;

    private KsMappingVisibilityWindow? _window;

    /// <summary>
    /// Each toggle's group, if it is in one.
    /// </summary>
    private readonly Dictionary<BaseButton, BaseButton> _groupOf = new();

    // What this window changed, to undo when it closes. Hidden sprites carry KsMappingHiddenComponent.
    private bool _decalsHidden;
    private bool _initialLight;
    private bool _initialFov;
    private bool _initialShadows;
    private bool _initialMarkers;
    private bool _initialSubfloor;
    private bool _capturedSettings;

    /// <summary>
    /// The client-wide settings as they were after this window last set them, to notice when something else changes
    /// one.
    /// </summary>
    private Settings _lastSeen;

    private readonly record struct Settings(bool Light, bool Fov, bool Shadows, bool Markers, bool SubFloor);

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";
    private static readonly ProtoId<TagPrototype> PipeShapeSpawnerTag = "KsPipeShapeSpawner";

    public void ToggleWindow()
    {
        EnsureWindow();

        if (_window!.IsOpen)
            _window.Close();
        else
            _window.Open();
    }

    private void EnsureWindow()
    {
        if (_window is { Disposed: false })
            return;

        _window = UIManager.CreateWindow<KsMappingVisibilityWindow>();
        _window.OnOpen += OnWindowOpen;
        _window.OnClose += ResetVisibility;

        _groupOf.Clear();
        foreach (var (group, children) in Groups(_window))
        {
            foreach (var child in children)
            {
                _groupOf[child] = group;
            }
        }

        foreach (var button in AllToggles(_window))
        {
            button.OnPressed += _ => Apply();
        }

        LayoutContainer.SetAnchorPreset(_window, LayoutContainer.LayoutPreset.CenterTop);
    }

    /// <summary>
    /// Which toggles sit under which group. Atmos is both a child of Underfloor and the group of the pipe spawners,
    /// which are markers but are shown and hidden with the pipes they become rather than with other markers.
    /// </summary>
    private static IEnumerable<(BaseButton Group, BaseButton[] Children)> Groups(KsMappingVisibilityWindow window)
    {
        yield return (window.Light, [window.Fov, window.Shadows]);
        yield return (window.Entities, [window.Markers, window.Walls, window.Airlocks]);
        yield return (window.Underfloor, [window.SubFloor, window.Cables, window.Disposal, window.Atmos]);
        yield return (window.Atmos, [window.PipeSpawners]);
    }

    private static IEnumerable<BaseButton> AllToggles(KsMappingVisibilityWindow window)
    {
        return
        [
            window.Light, window.Fov, window.Shadows,
            window.Entities, window.Markers, window.Walls, window.Airlocks,
            window.Decals,
            window.Underfloor, window.SubFloor, window.Cables, window.Disposal, window.Atmos, window.PipeSpawners,
        ];
    }

    /// <summary>
    /// Records the state to return to on close, and sets every toggle to match what is shown now.
    /// </summary>
    private void OnWindowOpen()
    {
        var window = _window!;
        if (!_capturedSettings)
        {
            _initialLight = _lightManager.Enabled;
            _initialFov = _eyeManager.CurrentEye.DrawFov;
            _initialShadows = _lightManager.DrawShadows;
            _initialMarkers = _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible;
            _initialSubfloor = _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll;
            _capturedSettings = true;
        }

        window.Light.Pressed = _lightManager.Enabled;
        window.Fov.Pressed = _eyeManager.CurrentEye.DrawFov;
        window.Shadows.Pressed = _lightManager.DrawShadows;
        // Pipe spawners are markers too, and either toggle being on shows markers.
        var markersVisible = _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible;
        window.Markers.Pressed = markersVisible;
        window.PipeSpawners.Pressed = markersVisible;
        window.SubFloor.Pressed = _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll;

        // Nothing is hidden by this window while it is closed.
        window.Entities.Pressed = true;
        window.Walls.Pressed = true;
        window.Airlocks.Pressed = true;
        window.Decals.Pressed = true;
        window.Underfloor.Pressed = true;
        window.Cables.Pressed = true;
        window.Disposal.Pressed = true;
        window.Atmos.Pressed = true;

        RefreshDisabled();
        _lastSeen = ReadSettings();
    }

    private Settings ReadSettings()
    {
        return new Settings(
            _lightManager.Enabled,
            _eyeManager.CurrentEye.DrawFov,
            _lightManager.DrawShadows,
            _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible,
            _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll);
    }

    /// <summary>
    /// Follows a client-wide setting changed by something other than this window: its toggle takes the new value, and
    /// everything is re-applied, so a group turned back on brings back its children.
    /// </summary>
    /// <remarks>
    /// Polled, as the engine raises nothing when lighting, FOV or shadows change, and the current eye itself can change.
    /// Five reads a frame, and only while the window is open.
    /// </remarks>
    public override void FrameUpdate(FrameEventArgs args)
    {
        if (_window is not { IsOpen: true } window || !_capturedSettings)
            return;

        var seen = ReadSettings();
        if (seen == _lastSeen)
            return;

        if (seen.Light != _lastSeen.Light)
            window.Light.Pressed = seen.Light;
        if (seen.Fov != _lastSeen.Fov)
            window.Fov.Pressed = seen.Fov;
        if (seen.Shadows != _lastSeen.Shadows)
            window.Shadows.Pressed = seen.Shadows;
        if (seen.SubFloor != _lastSeen.SubFloor)
            window.SubFloor.Pressed = seen.SubFloor;
        if (seen.Markers != _lastSeen.Markers)
        {
            // Showing or hiding markers from outside covers every marker, the pipe spawners included.
            window.Markers.Pressed = seen.Markers;
            window.PipeSpawners.Pressed = seen.Markers;
        }

        Apply();
    }

    /// <summary>
    /// Whether a toggle is in effect: it and every group above it are on.
    /// </summary>
    private bool IsOn(BaseButton button)
    {
        for (BaseButton? current = button; current != null; current = _groupOf.GetValueOrDefault(current))
        {
            if (!current.Pressed)
                return false;
        }

        return true;
    }

    private void RefreshDisabled()
    {
        foreach (var (child, group) in _groupOf)
        {
            child.Disabled = !IsOn(group);
        }
    }

    /// <summary>
    /// Makes what is shown match every toggle.
    /// </summary>
    private void Apply()
    {
        if (_window is not { } window)
            return;

        RefreshDisabled();

        _lightManager.Enabled = IsOn(window.Light);
        _eyeManager.CurrentEye.DrawFov = IsOn(window.Fov);
        _lightManager.DrawShadows = IsOn(window.Shadows);
        _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll = IsOn(window.SubFloor);

        if (_decalsHidden == IsOn(window.Decals))
        {
            _entitySystemManager.GetEntitySystem<DecalSystem>().ToggleOverlay();
            _decalsHidden = !_decalsHidden;
        }

        // Before the sprites: setting it shows or hides every marker, and the sprite pass then hides whichever kind of
        // marker is off.
        _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible = IsOn(window.Markers) || IsOn(window.PipeSpawners);

        ApplySprites(window);

        // A toggle whose group is off writes its setting off, so read back what was written, not the toggles.
        _lastSeen = ReadSettings();
    }

    private void ApplySprites(KsMappingVisibilityWindow window)
    {
        var entities = IsOn(window.Entities);
        var walls = IsOn(window.Walls);
        var airlocks = IsOn(window.Airlocks);
        var markers = IsOn(window.Markers);
        var pipeSpawners = IsOn(window.PipeSpawners);
        var cables = IsOn(window.Cables);
        var disposal = IsOn(window.Disposal);
        var atmos = IsOn(window.Atmos);

        var tagSystem = _entitySystemManager.GetEntitySystem<TagSystem>();
        var query = _entityManager.AllEntityQueryEnumerator<SpriteComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out var spriteComponent, out var metaDataComponent))
        {
            var show = entities;
            if (show)
            {
                var id = metaDataComponent.EntityPrototype?.ID;
                if (!walls && tagSystem.HasTag(uid, WallTag)
                    || !airlocks && _entityManager.HasComponent<AirlockComponent>(uid)
                    || !(markers && pipeSpawners) && IsHiddenMarker(uid, tagSystem, markers, pipeSpawners)
                    || !cables && IsCable(uid, id)
                    || !disposal && id?.StartsWith("Disposal", StringComparison.Ordinal) == true
                    || !atmos && _entityManager.HasComponent<PipeAppearanceComponent>(uid))
                    show = false;
            }

            SetVisible((uid, spriteComponent), show);
        }
    }

    /// <summary>
    /// Whether a marker is one whose toggle is off: pipe spawners have their own, every other marker is a marker.
    /// </summary>
    private bool IsHiddenMarker(EntityUid uid, TagSystem tagSystem, bool markers, bool pipeSpawners)
    {
        if (!_entityManager.HasComponent<MarkerComponent>(uid))
            return false;

        return tagSystem.HasTag(uid, PipeShapeSpawnerTag) ? !pipeSpawners : !markers;
    }

    private bool IsCable(EntityUid uid, string? id)
    {
        return _entityManager.HasComponent<CableVisualizerComponent>(uid)
               || id?.StartsWith("CableTerminal", StringComparison.Ordinal) == true
               || id?.StartsWith("CableApcExtension", StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// Hides a sprite, remembering whether it was visible, or puts a sprite this window hid back.
    /// </summary>
    private void SetVisible(Entity<SpriteComponent> entity, bool show)
    {
        var spriteSystem = _entitySystemManager.GetEntitySystem<SpriteSystem>();
        var hidden = _entityManager.TryGetComponent<KsMappingHiddenComponent>(entity, out var hiddenComponent);
        if (!show)
        {
            if (!hidden)
                _entityManager.EnsureComponent<KsMappingHiddenComponent>(entity).WasVisible = entity.Comp.Visible;

            spriteSystem.SetVisible(entity.AsNullable(), false);
            return;
        }

        if (hiddenComponent == null)
            return;

        var wasVisible = hiddenComponent.WasVisible;
        _entityManager.RemoveComponent<KsMappingHiddenComponent>(entity);
        spriteSystem.SetVisible(entity.AsNullable(), RestoredVisibility(entity, wasVisible));
    }

    /// <summary>
    /// A marker is shown as the marker system says now, not as it was when hidden.
    /// </summary>
    private bool RestoredVisibility(EntityUid uid, bool original)
    {
        return _entityManager.HasComponent<MarkerComponent>(uid)
            ? _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible
            : original;
    }

    /// <summary>
    /// Undoes everything the window changed. Runs whenever it closes.
    /// </summary>
    /// <remarks>
    /// Also runs when the client disconnects from the mapping editor, after the entity systems are gone: then there is
    /// nothing left to restore entities in, and only the client-wide settings are put back.
    /// </remarks>
    private void ResetVisibility()
    {
        if (_capturedSettings)
        {
            _lightManager.Enabled = _initialLight;
            _eyeManager.CurrentEye.DrawFov = _initialFov;
            _lightManager.DrawShadows = _initialShadows;
            if (_entitySystemManager.TryGetEntitySystem<MarkerSystem>(out var markerSystem))
                markerSystem.MarkersVisible = _initialMarkers;
            if (_entitySystemManager.TryGetEntitySystem<SubFloorHideSystem>(out var subFloorHideSystem))
                subFloorHideSystem.ShowAll = _initialSubfloor;
            _capturedSettings = false;
        }

        if (_entitySystemManager.TryGetEntitySystem<SpriteSystem>(out var spriteSystem))
        {
            // Gathered first, so that the components can go at once.
            var hidden = new List<Entity<SpriteComponent, KsMappingHiddenComponent>>();
            var hiddenQuery = _entityManager.AllEntityQueryEnumerator<SpriteComponent, KsMappingHiddenComponent>();
            while (hiddenQuery.MoveNext(out var uid, out var spriteComponent, out var hiddenComponent))
                hidden.Add((uid, spriteComponent, hiddenComponent));

            foreach (var entity in hidden)
            {
                _entityManager.RemoveComponent<KsMappingHiddenComponent>(entity);
                spriteSystem.SetVisible((entity.Owner, entity.Comp1), RestoredVisibility(entity, entity.Comp2.WasVisible));
            }
        }

        if (_decalsHidden && _entitySystemManager.TryGetEntitySystem<DecalSystem>(out var decalSystem))
            decalSystem.ToggleOverlay();
        _decalsHidden = false;
    }

    /// <summary>
    /// Undoes everything the window changed and closes it, as leaving the mapping editor does.
    /// </summary>
    public void ResetMappingVisibility()
    {
        ResetVisibility();
        _window?.Close();
    }
}
