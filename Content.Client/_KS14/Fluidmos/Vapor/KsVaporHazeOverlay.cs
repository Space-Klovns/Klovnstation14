using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.OverlayZIndex;
using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     Draws the haze of <see cref="KsVaporHazeSystem"/> over mobs and doors but below flames and visible gas, and lit like that gas, so it is dark in the dark.
///         A shader makes thick haze uneven.
/// </summary>
public sealed partial class KsVaporHazeOverlay : Overlay
{
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsHazeSightSystem _hazeSightSystem = default!;
    [Dependency] private KsVaporHazeSystem _hazeSystem = default!;
    [Dependency] private EntityQuery<KsHazeEdgesComponent> _edgesQuery = default!;
    [Dependency] private EntityQuery<KsVaporHazeFadeComponent> _fadeQuery = default!;

    private static readonly ProtoId<ShaderPrototype> Shader = "KsVaporHaze";
    public static readonly ResPath NoisePath = new("/Textures/_KS14/Effects/Haze/cloud_noise.png");

    private ShaderInstance? _shader;
    private readonly KsVaporHazeMesh _mesh = new();
    private List<Entity<MapGridComponent>> _grids = new();

    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    public KsVaporHazeOverlay()
    {
        ZIndex = (int)WorldSpaceEntitiesZIndex.VaporHaze;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _grids.Clear();
        if (args.MapId == MapId.Nullspace || _hazeSystem.MaximumOpacity <= 0f || _entityManager.Count<KsVaporHazeFadeComponent>() == 0)
            return false;

        _mapSystem.FindGridsIntersecting(args.MapId, args.WorldAABB, ref _grids, approx: true);
        return _grids.Count > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var texture = UseShader(handle);
        foreach (var (gridUid, _) in _grids)
        {
            if (!_fadeQuery.TryComp(gridUid, out var fadeComponent) || fadeComponent.Chunks.Count == 0)
                continue;

            var (_, _, worldMatrix, inverseWorldMatrix) = _transformSystem.GetWorldPositionRotationMatrixWithInv(gridUid);
            if (!_mesh.Gather(fadeComponent.Chunks, inverseWorldMatrix.TransformBox(args.WorldBounds)))
                continue;

            _mesh.SetEdges(_edgesQuery.CompOrNull(gridUid)?.Chunks);
            _mesh.SetSight(_hazeSightSystem.Get(args.Viewport.Eye, gridUid));
            handle.SetTransform(worldMatrix);
            while (_mesh.BuildBatch(_hazeSystem.MaximumOpacity))
            {
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, texture, _mesh.Indices.AsSpan(0, _mesh.IndexCount), _mesh.Vertices.AsSpan(0, _mesh.VertexCount));
            }
        }

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(null);
    }

    /// <returns>The texture to draw haze with.</returns>
    private Texture UseShader(DrawingHandleWorld handle)
    {
        if (_hazeSystem.Unevenness <= 0f)
        {
            handle.UseShader(null);
            return Texture.White;
        }

        _shader ??= _prototypeManager.Index(Shader).InstanceUnique();
        _shader.SetParameter("unevenness", _hazeSystem.Unevenness);
        _shader.SetParameter("maximumOpacity", _hazeSystem.MaximumOpacity);
        _shader.SetParameter("drift", _hazeSystem.Drift);
        handle.UseShader(_shader);
        return _resourceCache.GetResource<TextureResource>(NoisePath).Texture;
    }

    protected override void DisposeBehavior()
    {
        base.DisposeBehavior();

        _shader?.Dispose();
    }
}
