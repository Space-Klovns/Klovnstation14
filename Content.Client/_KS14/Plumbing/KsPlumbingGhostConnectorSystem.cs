using Content.Shared._KS14.Atmos.Piping;
using Content.Shared._Starlight.Atmos;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Plumbing;

/// <summary>
///     Draws a plumbing machine's duct stubs on its placement ghost.
///         The real stubs only show once the server reports the machine's nodes, which a ghost never gets,
///         and the RPLD's layer-variant ghost is rebuilt from bare textures without them.
/// </summary>
public sealed partial class KsPlumbingGhostConnectorSystem : EntitySystem
{
    [Dependency] private IPlacementManager _placementManager = default!;
    [Dependency] private SpriteSystem _spriteSystem = default!;
    [Dependency] private KsPipeNodePrototypeSystem _pipeNodePrototypeSystem = default!;

    private const string GhostLayerPrefix = "KsGhostDuctConnector";

    private static readonly PipeDirection[] CardinalDirections =
    [
        PipeDirection.North,
        PipeDirection.South,
        PipeDirection.East,
        PipeDirection.West,
    ];

    /// <summary>
    ///     The ghost entity and prototype the stubs were last drawn for, so each ghost is decorated once.
    /// </summary>
    private (EntityUid Ghost, string Prototype)? _decorated;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // The ghost entity is only exposed on the concrete manager.
        if (_placementManager is not PlacementManager placementManager
            || !placementManager.IsActive
            || placementManager.CurrentPlacementOverlayEntity is not { } ghostUid
            || placementManager.CurrentPermission?.EntityType is not { } prototypeId)
        {
            _decorated = null;
            return;
        }

        if (_decorated is { } decorated && decorated.Ghost == ghostUid && decorated.Prototype == prototypeId)
            return;

        _decorated = (ghostUid, prototypeId);

        if (!TryComp<SpriteComponent>(ghostUid, out var spriteComponent))
            return;

        DrawStubs(new Entity<SpriteComponent>(ghostUid, spriteComponent), prototypeId);
    }

    private void DrawStubs(Entity<SpriteComponent> ghost, string prototypeId)
    {
        if (!ProtoMan.TryIndex<EntityPrototype>(prototypeId, out var prototype)
            || !prototype.TryGetComponent<PlumbingConnectorAppearanceComponent>(out var connectorComponent, Factory))
            return;

        var directions = PipeDirection.None;
        foreach (var node in _pipeNodePrototypeSystem.GetPrototypeNodes(prototypeId))
        {
            if (node.Kind == PipeNodeKind.Plumbing)
                directions |= node.Direction;
        }

        var pipeLayerIndex = prototype.TryGetComponent<AtmosPipeLayersComponent>(out var pipeLayersComponent, Factory)
            ? (int)pipeLayersComponent.CurrentPipeLayer
            : 0;
        pipeLayerIndex = Math.Clamp(pipeLayerIndex, 0, connectorComponent.Disconnected.Length - 1);
        var stubSprite = connectorComponent.Disconnected[pipeLayerIndex];

        foreach (var direction in CardinalDirections)
        {
            var layerKey = GhostLayerPrefix + direction;
            if (_spriteSystem.LayerMapTryGet(ghost.AsNullable(), layerKey, out _, false) || !directions.HasDirection(direction))
                continue;

            // Index 0 puts the stub under the machine, as the real stubs are.
            _spriteSystem.AddBlankLayer(ghost, 0);
            Entity<SpriteComponent?> ghostEntity = ghost.AsNullable();
            _spriteSystem.LayerMapSet(ghostEntity, layerKey, 0);
            _spriteSystem.LayerSetRsi(ghostEntity, 0, stubSprite.RsiPath);
            _spriteSystem.LayerSetRsiState(ghostEntity, 0, stubSprite.RsiState);
            _spriteSystem.LayerSetDirOffset(ghostEntity, 0, ToDirectionOffset(direction));
            _spriteSystem.LayerSetOffset(ghostEntity, 0, direction.ToDirection().ToVec() * connectorComponent.Offset);
        }
    }

    /// <summary>
    ///     The stub art faces south; this turns it to face <paramref name="direction"/>, as <c>PlumbingConnectorAppearanceSystem</c> does.
    /// </summary>
    private static SpriteComponent.DirectionOffset ToDirectionOffset(PipeDirection direction) => direction switch
    {
        PipeDirection.North => SpriteComponent.DirectionOffset.Flip,
        PipeDirection.East => SpriteComponent.DirectionOffset.CounterClockwise,
        PipeDirection.West => SpriteComponent.DirectionOffset.Clockwise,
        _ => SpriteComponent.DirectionOffset.None,
    };
}
