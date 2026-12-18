using Content.Client.Gameplay;
using Content.Client.Hands.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared._Starlight.Atmos.EntitySystems;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Placement;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using System.Numerics;
using static Robust.Client.Placement.PlacementManager;
/* using Content.Shared.Atmos.EntitySystems; */ // KS14: removed, pipe layers now resolved via variant collection

namespace Content.Client._Starlight.RCD;

/// <summary>
/// Funkystation
/// Allows users to place RCD prototypes with atmos pipe layers on different layers depending on how the mouse cursor is positioned within a grid tile.
/// </summary>
/// <remarks>
/// This placement mode is not on the engine because it is content specific.
/// </remarks>
public sealed partial class AlignRPDAtmosPipeLayers : PlacementMode
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _protoManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IEntityNetworkManager _entityNetwork = default!;

    private readonly SharedMapSystem _mapSystem;
    private readonly SharedTransformSystem _transformSystem;
/* private readonly SharedAtmosPipeLayersSystem _pipeLayersSystem; */ // KS14: removed, pipe layers now resolved via variant collection
    private readonly SpriteSystem _spriteSystem;
    private readonly RCDSystem _rcdSystem;
    private readonly HandsSystem _handsSystem;

    private const float SearchBoxSize = 2f;
    private const float MouseDeadzoneRadius = 0.25f;
    private const float PlaceColorBaseAlpha = 0.5f;
    private const float GuideRadius = 0.1f;
    private const float GuideOffset = 0.21875f;

    private EntityCoordinates _mouseCoordsRaw = default;
    private AtmosPipeLayer _currentLayer = AtmosPipeLayer.Primary; // KS14: per placement instance, not static
    // KS14 start: throttle eye rotation resends
    private static readonly TimeSpan EyeRotationResendInterval = TimeSpan.FromSeconds(0.5);
    private float? _lastSentEyeRotation;
    private TimeSpan _nextEyeRotationResend;
    // KS14 end
    /* private static float? _currentEyeRotation = null; */ // KS14: removed, the client compares against the server-confirmed rotation
    private Color _guideColor = new(0, 0, 0.5785f);

    public AlignRPDAtmosPipeLayers(PlacementManager pMan) : base(pMan)
    {
        IoCManager.InjectDependencies(this);
        _mapSystem = _entityManager.System<SharedMapSystem>();
        _transformSystem = _entityManager.System<SharedTransformSystem>();
        _spriteSystem = _entityManager.System<SpriteSystem>();
        _rcdSystem = _entityManager.System<RCDSystem>();
        /* _pipeLayersSystem = _entityManager.System<SharedAtmosPipeLayersSystem>(); */ // KS14: removed, pipe layers now resolved via variant collection
        _handsSystem = _entityManager.System<HandsSystem>();
        ValidPlaceColor = ValidPlaceColor.WithAlpha(PlaceColorBaseAlpha);
    }

    public override void Render(in OverlayDrawArgs args)
    {
        // Early exit if mouse is out of interaction range
        if (_playerManager.LocalSession?.AttachedEntity is not { } player ||
            !_entityManager.TryGetComponent<TransformComponent>(player, out var xform) ||
            !_transformSystem.InRange(xform.Coordinates, MouseCoords, SharedInteractionSystem.InteractionRange))
        {
            return;
        }

        var gridUid = _transformSystem.GetGrid(MouseCoords);

        if (gridUid == null || !_entityManager.TryGetComponent<MapGridComponent>(gridUid, out var grid))
            return;

        if (!_handsSystem.TryGetActiveItem(player, out var heldEntity) ||
            !_entityManager.TryGetComponent<RCDComponent>(heldEntity, out var rcd))
            return;

        // KS14 start: RPLD uses this layered placement mode too
        if (!rcd.IsRpd && !rcd.IsRPLD)
            return;
        // KS14 end

        // Draw guide circles for each pipe layer if we are not in line/grid placing mode
        if (rcd.CurrentMode == RpdMode.Free && pManager.PlacementType == PlacementTypes.None)
        {
            var gridRotation = _transformSystem.GetWorldRotation(gridUid.Value);
            var worldPosition = _mapSystem.LocalToWorld(gridUid.Value, grid, MouseCoords.Position);
            var direction = (_eyeManager.CurrentEye.Rotation + gridRotation + Math.PI / 2).GetCardinalDir();
            var multi = (direction == Direction.North || direction == Direction.South) ? -1f : 1f;

            args.WorldHandle.DrawCircle(worldPosition, GuideRadius, _guideColor);
            args.WorldHandle.DrawCircle(worldPosition + gridRotation.RotateVec(new Vector2(multi * GuideOffset, GuideOffset)), GuideRadius, _guideColor);
            args.WorldHandle.DrawCircle(worldPosition - gridRotation.RotateVec(new Vector2(multi * GuideOffset, GuideOffset)), GuideRadius, _guideColor);
        }

        // KS14: replaced render call with InnerRender
        InnerRender(args, xform);
    }

    // KS14 Start
    [Dependency] private Robust.Shared.Timing.IGameTiming _gameTiming = default!;
    private static readonly SpriteSpecifier RotArrowSprite = new SpriteSpecifier.Rsi(new("/Textures/Markers/teg_arrow.rsi"), "arrow");

    // COPIED FROM AlignRCDConstruction FFS
    private void InnerRender(OverlayDrawArgs args, TransformComponent transformComponent)
    {
        var uid = pManager.CurrentPlacementOverlayEntity;
        if (!pManager.EntityManager.TryGetComponent(uid, out SpriteComponent? spriteComponent) ||
            !spriteComponent.Visible)
        {
            return;
        }

        var locationcollection = pManager.PlacementType switch
        {
            PlacementTypes.None => SingleCoordinate(),
            PlacementTypes.Line => LineCoordinates(),
            PlacementTypes.Grid => GridCoordinates(),
            _ => SingleCoordinate()
        };

        var directionAngle = pManager.Direction.ToAngle();
        var worldHandle = args.WorldHandle;

        var arrowTexture = _spriteSystem.GetFrame(RotArrowSprite, _gameTiming.CurTime, loop: true);
        var spriteBounds = _spriteSystem.GetLocalBounds((uid.Value, spriteComponent));

        var topRight = spriteBounds.TopRight;
        var arrowOffset = new Vector2(0f, spriteBounds.Height * -0.75f);
        var eyeRotation = args.Viewport.Eye?.Rotation ?? default;
        var dontDrawArrow = pManager.EntityManager.HasComponent<_KS14.Rcd.KsRcdPlacementNoHintComponent>(uid);

        foreach (var coordinate in locationcollection)
        {
            if (!coordinate.IsValid(pManager.EntityManager))
                continue;

            var worldPos = _transformSystem.ToMapCoordinates(coordinate).Position;
            var worldRot = _transformSystem.GetWorldRotation(coordinate.EntityId) + directionAngle;

            var respectiveColor = IsValidPosition(coordinate) ? ValidPlaceColor : InvalidPlaceColor;

            _spriteSystem.SetColor((uid.Value, spriteComponent), respectiveColor);
            _spriteSystem.RenderSprite((uid.Value, spriteComponent), args.WorldHandle, eyeRotation, worldRot, worldPos);

            if (dontDrawArrow ||
                transformComponent.NoLocalRotation)
                continue;

            // TODO LCDC: Fix chemical beacon somehow being locked to only north/south idk how

            // Just ArrowOffset because the worldhandle matrix is relative to the sprite kinda
            // also -topRight because the above is relative to the top-right of the sprite, not center
            worldHandle.SetTransform(Matrix3Helpers.CreateTransform(worldPos, -eyeRotation) * spriteComponent.LocalMatrix);
            worldHandle.DrawTexture(arrowTexture, directionAngle.RotateVec(arrowOffset) - topRight, directionAngle, modulate: respectiveColor);
        }
    }
    // KS14 End

    public override void AlignPlacementMode(ScreenCoordinates mouseScreen)
    {
        _mouseCoordsRaw = ScreenToCursorGrid(mouseScreen);
        MouseCoords = _mouseCoordsRaw.AlignWithClosestGridTile(SearchBoxSize, _entityManager);

        var gridId = _transformSystem.GetGrid(MouseCoords);

        if (!_entityManager.TryGetComponent<MapGridComponent>(gridId, out var mapGrid))
            return;

        CurrentTile = _mapSystem.GetTileRef(gridId.Value, mapGrid, MouseCoords);

        float tileSize = mapGrid.TileSize;
        GridDistancing = tileSize;

        if (pManager.CurrentPermission!.IsTile)
        {
            MouseCoords = new EntityCoordinates(MouseCoords.EntityId, new Vector2(CurrentTile.X + tileSize / 2,
                CurrentTile.Y + tileSize / 2));
        }
        else
        {
            MouseCoords = new EntityCoordinates(MouseCoords.EntityId, new Vector2(CurrentTile.X + tileSize / 2 + pManager.PlacementOffset.X,
                CurrentTile.Y + tileSize / 2 + pManager.PlacementOffset.Y));
        }

        var player = _playerManager.LocalSession?.AttachedEntity;
        if (player == null)
            return;

        if (!_handsSystem.TryGetActiveItem(player.Value, out var heldEntity))
            return;

        if (!_entityManager.TryGetComponent<RCDComponent>(heldEntity, out var rcd) || (!rcd.IsRpd && !rcd.IsRPLD /* KS14: RPLD layer placement */))
            return;

        if (!_entityManager.TryGetComponent<TransformComponent>(player.Value, out var playerXform))
            return;

        if (!_transformSystem.InRange(playerXform.Coordinates, MouseCoords, SharedInteractionSystem.InteractionRange))
            return;

        var mouseCoordsDiff = _mouseCoordsRaw.Position - MouseCoords.Position;
        var newLayer = AtmosPipeLayer.Primary; // fallback

        // Get held RCD to check CurrentMode
        switch (rcd.CurrentMode)
        {
            case RpdMode.Primary:
                newLayer = AtmosPipeLayer.Primary;
                break;

            case RpdMode.Secondary:
                newLayer = AtmosPipeLayer.Secondary;
                break;

            case RpdMode.Tertiary:
                newLayer = AtmosPipeLayer.Tertiary;
                break;

            case RpdMode.Free:
                // Only in Free mode do we use mouse direction
                if (mouseCoordsDiff.Length() > MouseDeadzoneRadius)
                {
                    var gridRotation = _transformSystem.GetWorldRotation(gridId.Value);
                    var rawAngle = new Angle(mouseCoordsDiff);
                    var eyeRotation = _eyeManager.CurrentEye.Rotation;
                    var direction = (rawAngle + eyeRotation + gridRotation + Math.PI / 2).GetCardinalDir();
                    newLayer = (direction == Direction.North || direction == Direction.East)
                        ? AtmosPipeLayer.Secondary
                        : AtmosPipeLayer.Tertiary;
                }
                break;
        }

        // Update layer if changed
        if (newLayer != _currentLayer)
            _currentLayer = newLayer;

        if (rcd.CurrentMode == RpdMode.Free)
            UpdateEyeRotation(heldEntity.Value, rcd, _eyeManager.CurrentEye.Rotation); // KS14: compare against the synced value

        UpdatePlacer(_currentLayer);
    }

    // Since player eye rotation isn't networked and there is a comment warning against doing so,
    // we need a way of sending current eye rotation to the rpd for correct layer placement.
    // I'm sure there's a better solution for this but I haven't found it
    private void UpdateEyeRotation(EntityUid heldEntity, RCDComponent rcd, Angle eyeRotation)
    {
        // KS14 start: keep sending until the server confirms the rotation, so a new RPD or a dropped early event still works
        var rotation = (float)eyeRotation.Theta;
        if (rcd.LastKnownEyeRotation == rotation)
            return;

        // Send a new rotation at once; repeat an unconfirmed one at most every EyeRotationResendInterval, not every frame.
        if (_lastSentEyeRotation == rotation && _gameTiming.RealTime < _nextEyeRotationResend)
            return;

        _lastSentEyeRotation = rotation;
        _nextEyeRotationResend = _gameTiming.RealTime + EyeRotationResendInterval;
        _entityNetwork.SendSystemNetworkMessage(new RPDEyeRotationEvent(_entityManager.GetNetEntity(heldEntity), rotation));
        // KS14 end
    }

    private void UpdatePlacer(AtmosPipeLayer layer)
    {
        // KS14 start: resolve pipe layer variants via variant collection
        if (pManager.CurrentPermission?.EntityType == null)
            return;

        // Determine the current entity prototype to be placed
        if (!_protoManager.Resolve<EntityPrototype>(pManager.CurrentPermission.EntityType, out var currentPrototype))
            return;

        // The prototype must be part of a variant collection
        if (!_protoManager.TryGetVariantCollection<EntityPrototype>(currentPrototype, out var altPrototypes))
            return;

        // The target layer must be a valid index in the variant collection
        if ((int)layer >= altPrototypes.Count)
            return;

        // Get the entity prototype ID for the target layer
        var newProtoId = altPrototypes[(int)layer];

        // Setting CurrentTextures respawns the ghost, so only do it when the layer variant changes, not every frame
        if (pManager.CurrentPermission.EntityType == newProtoId)
            return;

        if (_protoManager.Resolve(newProtoId, out var newProto))
        {
            // KS14 end
            // Update the placed prototype
            pManager.CurrentPermission.EntityType = newProtoId;

            // Update the appearance of the ghost sprite
            if (newProto.TryGetComponent<SpriteComponent>(out var sprite, _entityManager.ComponentFactory))
            {
                var textures = new List<IDirectionalTextureProvider>();
                var layerColors = new List<Color>(); // KS14: tint each ghost layer like the real sprite

                foreach (var spriteLayer in sprite.AllLayers)
                {
                    if (spriteLayer.ActualRsi?.Path != null && spriteLayer.RsiState.Name != null)
                    {
                        textures.Add(_spriteSystem.RsiStateLike(new SpriteSpecifier.Rsi(spriteLayer.ActualRsi.Path, spriteLayer.RsiState.Name)));
                        layerColors.Add(spriteLayer.Color); // KS14
                    }
                }

                pManager.CurrentTextures = textures;

                // KS14 start: CurrentTextures rebuilds the ghost with NoRotation set and plain layers, so
                // single-direction sprites (fluid ducts) stopped turning with the ghost and lost their tint.
                // Restore what the variant's own sprite does.
                if (pManager.CurrentPlacementOverlayEntity is { } overlayUid
                    && _entityManager.TryGetComponent<SpriteComponent>(overlayUid, out var overlaySprite))
                {
                    Entity<SpriteComponent?> overlayEntity = (overlayUid, overlaySprite);
                    _spriteSystem.SetOffset(overlayEntity, sprite.Offset);
                    overlaySprite.NoRotation = sprite.NoRotation;
                    for (var i = 0; i < layerColors.Count; i++)
                    {
                        _spriteSystem.LayerSetColor(overlayEntity, i, layerColors[i]);
                    }
                }
                // KS14 end
            }
        }
    }

    public override bool IsValidPosition(EntityCoordinates position)
    {
        var player = _playerManager.LocalSession?.AttachedEntity;

        // If the destination is out of interaction range, set the placer alpha to zero
        if (!_entityManager.TryGetComponent<TransformComponent>(player, out var xform))
            return false;

        if (!_transformSystem.InRange(xform.Coordinates, position, SharedInteractionSystem.InteractionRange))
        {
            InvalidPlaceColor = InvalidPlaceColor.WithAlpha(0);
            return false;
        }

        // Otherwise restore the alpha value
        else
        {
            InvalidPlaceColor = InvalidPlaceColor.WithAlpha(PlaceColorBaseAlpha);
        }

        // Determine if player is carrying an RCD in their active hand
        if (!_handsSystem.TryGetActiveItem(player.Value, out var heldEntity))
            return false;

        if (!_entityManager.TryGetComponent<RCDComponent>(heldEntity, out var rcd))
            return false;

        var gridUid = _transformSystem.GetGrid(position);
        if (!_entityManager.TryGetComponent<MapGridComponent>(gridUid, out var mapGrid))
            return false;
        var tile = _mapSystem.GetTileRef(gridUid.Value, mapGrid, position);
        var posVector = _mapSystem.TileIndicesFor(gridUid.Value, mapGrid, position);

        // Determine if the user is hovering over a target
        var currentState = _stateManager.CurrentState;

        if (currentState is not GameplayStateBase screen)
            return false;

        var target = screen.GetClickedEntity(_transformSystem.ToMapCoordinates(_mouseCoordsRaw));

        // Determine if the RCD operation is valid or not
        if (!_rcdSystem.IsRCDOperationStillValid(heldEntity.Value, rcd, gridUid.Value, mapGrid, tile, posVector, pManager.Direction /* KS14: the ghost's direction, not the last one the server confirmed */, target, player.Value, false, _currentLayer /* KS14: check overlap on the ghost's layer */))
            return false;

        return true;
    }
}
