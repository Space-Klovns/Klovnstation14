using System.Numerics;
using Content.Client.UserInterface.Systems.Actions;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Enums;
using Robust.Shared.Map;

namespace Content.Client._KS14.Flood.Biomass;

/// <summary>
/// Draws the structure a Flood builder is aiming under its cursor, green where it can grow and red where it cannot.
/// </summary>
public sealed partial class KsFloodBuildPreviewOverlay : Overlay
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    private KsFloodBuildPreview _preview;

    public KsFloodBuildPreviewOverlay()
    {
        IoCManager.InjectDependencies(this);
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (_playerManager.LocalEntity is not { } userUid ||
            _userInterfaceManager.GetUIController<ActionUIController>().SelectingTargetFor is not { } actionUid)
            return false;

        var mouse = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace || mouse.MapId != args.MapId)
            return false;

        var transformSystem = _entityManager.System<SharedTransformSystem>();
        var target = _entityManager.System<SharedMapSystem>().TryFindGridAt(mouse, out var gridUid, out _)
            ? transformSystem.ToCoordinates(gridUid, mouse)
            : transformSystem.ToCoordinates(mouse);

        return _entityManager.System<KsFloodBuildingSystem>().TryGetPreview(actionUid, userUid, target, out _preview);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var texture = _entityManager.System<SpriteSystem>().GetPrototypeIcon(_preview.Prototype).Default;
        var color = _preview.Allowed ? Color.LimeGreen : Color.Red;
        var handle = args.WorldHandle;

        handle.SetTransform(_entityManager.System<SharedTransformSystem>().GetWorldMatrix(_preview.GridUid));
        var position = _preview.Spot.Position;
        handle.DrawRect(Box2.CenteredAround(position, Vector2.One), color.WithAlpha(0.3f));
        handle.DrawTextureRect(
            texture,
            Box2.CenteredAround(position, (Vector2)texture.Size / EyeManager.PixelsPerMeter),
            color.WithAlpha(0.7f));
        handle.SetTransform(Matrix3x2.Identity);
    }
}
