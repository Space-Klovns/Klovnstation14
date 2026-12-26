using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Placement;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Rcd;

/// <summary>
///     Draws the placement ghost of the RCD-like placement modes, with an arrow showing which way it is turned.
/// </summary>
public static class KsRcdPlacementRenderer
{
    private static readonly SpriteSpecifier RotationArrowSprite = new SpriteSpecifier.Rsi(new("/Textures/Markers/teg_arrow.rsi"), "arrow");

    public static void Render(PlacementMode placementMode, in OverlayDrawArgs args, TimeSpan currentTime)
    {
        var placementManager = placementMode.pManager;
        var entityManager = placementManager.EntityManager;
        if (placementManager.CurrentPlacementOverlayEntity is not { } ghostUid ||
            !entityManager.TryGetComponent(ghostUid, out SpriteComponent? spriteComponent) ||
            !spriteComponent.Visible ||
            !entityManager.TryGetComponent(ghostUid, out TransformComponent? ghostTransformComponent))
        {
            return;
        }

        var spriteSystem = entityManager.System<SpriteSystem>();
        var transformSystem = entityManager.System<SharedTransformSystem>();
        var coordinates = placementManager.PlacementType switch
        {
            PlacementManager.PlacementTypes.Line => placementMode.LineCoordinates(),
            PlacementManager.PlacementTypes.Grid => placementMode.GridCoordinates(),
            _ => placementMode.SingleCoordinate(),
        };

        var directionAngle = placementManager.Direction.ToAngle();
        var worldHandle = args.WorldHandle;
        var spriteBounds = spriteSystem.GetLocalBounds((ghostUid, spriteComponent));
        // Just the arrow offset, because the world handle matrix is relative to the sprite; also minus the top right,
        //      because that offset is relative to the sprite's top right corner, not its centre.
        var arrowPosition = directionAngle.RotateVec(new Vector2(0f, spriteBounds.Height * -0.75f)) - spriteBounds.TopRight;
        var arrowTexture = spriteSystem.GetFrame(RotationArrowSprite, currentTime, loop: true);
        var eyeRotation = args.Viewport.Eye?.Rotation ?? default;
        var drawArrow = !ghostTransformComponent.NoLocalRotation &&
            !entityManager.HasComponent<KsRcdPlacementNoHintComponent>(ghostUid);

        foreach (var coordinate in coordinates)
        {
            if (!coordinate.IsValid(entityManager))
                continue;

            var worldPosition = transformSystem.ToMapCoordinates(coordinate).Position;
            var gridRotation = transformSystem.GetWorldRotation(coordinate.EntityId);
            var color = placementMode.IsValidPosition(coordinate) ? placementMode.ValidPlaceColor : placementMode.InvalidPlaceColor;

            spriteSystem.SetColor((ghostUid, spriteComponent), color);
            spriteSystem.RenderSprite((ghostUid, spriteComponent), worldHandle, eyeRotation, gridRotation + directionAngle, worldPosition);

            if (!drawArrow)
                continue;

            // TODO LCDC: the chemical beacon's ghost was reported locked to north/south. What it builds faces every way
            //      (KsRcdBeaconRotationTest), and the ghost's look hasn't been checked in a running client.
            // In the grid's frame, which the direction is given in, so the arrow points where the ghost faces.
            worldHandle.SetTransform(Matrix3Helpers.CreateTransform(worldPosition, gridRotation) * spriteComponent.LocalMatrix);
            worldHandle.DrawTexture(arrowTexture, arrowPosition, directionAngle, modulate: color);
        }
    }
}
