// Ported from Eclipsion: https://github.com/eclipsion-team/eclipsion
using Content.Client.Decals;
using Content.Client._KS14.Mapping;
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

namespace Content.Client.Mapping;

public sealed partial /* KS14: dependency injection */ class MappingVisibilityUIController : UIController
{
    [Dependency] private /* KS14: removed readonly */ IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private /* KS14: removed readonly */ IEntityManager _entityManager = default!;
    [Dependency] private /* KS14: removed readonly */ IEyeManager _eyeManager = default!;
    [Dependency] private /* KS14: removed readonly */ ILightManager _lightManager = default!;

    private MappingVisibilityWindow? _window;
    private readonly Dictionary<SpriteComponent, bool> _originalVisibility = new();
    private readonly HashSet<EntityUid> _mappingHidden = new();
    private bool _decalsHidden;
    private bool _initialLight;
    private bool _initialFov;
    private bool _initialShadows;
    private bool _initialMarkers;
    private bool _initialSubfloor;
    private bool _capturedSettings;

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    public void ToggleWindow()
    {
        EnsureWindow();

        if (_window!.IsOpen)
        {
            _window.Close();
        }
        else
        {
            _window.Open();
        }
    }

    private void EnsureWindow()
    {
        if (_window is { Disposed: false })
            return;

        _window = UIManager.CreateWindow<MappingVisibilityWindow>();

        if (!_capturedSettings)
        {
            _initialLight = _lightManager.Enabled;
            _initialFov = _eyeManager.CurrentEye.DrawFov;
            _initialShadows = _lightManager.DrawShadows;
            _initialMarkers = _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible;
            _initialSubfloor = _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll;
            _capturedSettings = true;
        }

        _window.Light.Pressed = _lightManager.Enabled;
        _window.Light.OnPressed += args => _lightManager.Enabled = args.Button.Pressed;

        _window.Fov.Pressed = _eyeManager.CurrentEye.DrawFov;
        _window.Fov.OnPressed += args => _eyeManager.CurrentEye.DrawFov = args.Button.Pressed;

        _window.Shadows.Pressed = _lightManager.DrawShadows;
        _window.Shadows.OnPressed += args => _lightManager.DrawShadows = args.Button.Pressed;

        _window.Entities.Pressed = true;
        _window.Entities.OnPressed += OnToggleEntitiesPressed;

        _window.Markers.Pressed = _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible;
        _window.Markers.OnPressed += args =>
        {
            _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible = args.Button.Pressed;
        };

        _window.Walls.Pressed = true;
        _window.Walls.OnPressed += args => ToggleWithTag(args, WallTag);

        _window.Airlocks.Pressed = true;
        _window.Airlocks.OnPressed += ToggleWithComp<AirlockComponent>;

        _window.Decals.Pressed = true;
        _window.Decals.OnPressed += _ =>
        {
            _entitySystemManager.GetEntitySystem<DecalSystem>().ToggleOverlay();
            _decalsHidden = !_decalsHidden;
        };

        _window.SubFloor.Pressed = _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll;
        _window.SubFloor.OnPressed += OnToggleSubfloorPressed;

        _window.Cables.Pressed = true;
        _window.Cables.OnPressed += ToggleCables;

        _window.Disposal.Pressed = true;
        _window.Disposal.OnPressed += ToggleDisposal;

        _window.Atmos.Pressed = true;
        _window.Atmos.OnPressed += ToggleWithComp<PipeAppearanceComponent>;

        LayoutContainer.SetAnchorPreset(_window, LayoutContainer.LayoutPreset.CenterTop);
    }

    private void OnToggleEntitiesPressed(BaseButton.ButtonEventArgs args)
    {
        var query = _entityManager.AllEntityQueryEnumerator<SpriteComponent>();

        if (args.Button.Pressed && _window != null)
        {
            _window.Markers.Pressed = true;
            _window.Walls.Pressed = true;
            _window.Airlocks.Pressed = true;
        }
        else if (_window != null)
        {
            _window.Markers.Pressed = false;
            _window.Walls.Pressed = false;
            _window.Airlocks.Pressed = false;
        }

        while (query.MoveNext(out var uid, out var sprite))
        {
            SetVisible(uid, sprite, args.Button.Pressed);
        }
    }

    private void OnToggleSubfloorPressed(BaseButton.ButtonEventArgs args)
    {
        _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll = args.Button.Pressed;

        if (args.Button.Pressed && _window != null)
        {
            _window.Cables.Pressed = true;
            _window.Atmos.Pressed = true;
            _window.Disposal.Pressed = true;
        }
    }

    private void ToggleWithComp<TComp>(BaseButton.ButtonEventArgs args) where TComp : IComponent
    {
        var query = _entityManager.AllEntityQueryEnumerator<TComp, SpriteComponent>();

        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            SetVisible(uid, sprite, args.Button.Pressed);
        }
    }

    private void ToggleWithTag(BaseButton.ButtonEventArgs args, ProtoId<TagPrototype> tag)
    {
        var query = _entityManager.AllEntityQueryEnumerator<TagComponent, SpriteComponent>();
        var tagSystem = _entityManager.EntitySysManager.GetEntitySystem<TagSystem>();

        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            if (tagSystem.HasTag(uid, tag))
                SetVisible(uid, sprite, args.Button.Pressed);
        }
    }

    private void ToggleDisposal(BaseButton.ButtonEventArgs args)
    {
        var query = _entityManager.AllEntityQueryEnumerator<MetaDataComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var metadata, out var sprite))
        {
            if (metadata.EntityPrototype?.ID.StartsWith("Disposal", StringComparison.Ordinal) == true)
                SetVisible(uid, sprite, args.Button.Pressed);
        }
    }

    private void ToggleCables(BaseButton.ButtonEventArgs args)
    {
        var query = _entityManager.AllEntityQueryEnumerator<MetaDataComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var metadata, out var sprite))
        {
            var id = metadata.EntityPrototype?.ID;
            if (_entityManager.HasComponent<CableVisualizerComponent>(uid) ||
                id?.StartsWith("CableTerminal", StringComparison.Ordinal) == true ||
                id?.StartsWith("CableApcExtension", StringComparison.Ordinal) == true)
                SetVisible(uid, sprite, args.Button.Pressed);
        }
    }

    private void SetVisible(EntityUid uid, SpriteComponent sprite, bool show)
    {
        _originalVisibility.TryAdd(sprite, sprite.Visible);
        sprite.Visible = show && _originalVisibility[sprite];
        if (!show)
        {
            _entityManager.EnsureComponent<KsMappingHiddenComponent>(uid);
            _mappingHidden.Add(uid);
        }
        else if (_mappingHidden.Remove(uid))
            _entityManager.RemoveComponent<KsMappingHiddenComponent>(uid);
    }

    public void ResetMappingVisibility()
    {
        foreach (var (sprite, visible) in _originalVisibility)
            sprite.Visible = visible;
        _originalVisibility.Clear();
        foreach (var uid in _mappingHidden)
        {
            if (_entityManager.EntityExists(uid))
                _entityManager.RemoveComponent<KsMappingHiddenComponent>(uid);
        }
        _mappingHidden.Clear();
        if (_decalsHidden)
            _entitySystemManager.GetEntitySystem<DecalSystem>().ToggleOverlay();
        _decalsHidden = false;
        if (_capturedSettings)
        {
            _lightManager.Enabled = _initialLight;
            _eyeManager.CurrentEye.DrawFov = _initialFov;
            _lightManager.DrawShadows = _initialShadows;
            _entitySystemManager.GetEntitySystem<MarkerSystem>().MarkersVisible = _initialMarkers;
            _entitySystemManager.GetEntitySystem<SubFloorHideSystem>().ShowAll = _initialSubfloor;
            _capturedSettings = false;
        }
        _window?.Close();
        _window = null;
    }
}
