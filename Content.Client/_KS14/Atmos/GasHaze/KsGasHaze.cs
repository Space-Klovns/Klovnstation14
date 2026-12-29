using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Atmos.GasHaze;

/// <summary>
///     Draws one gas of a grid the way vapor haze is drawn, blended from the middle of each tile to the middle of the next,
///         with the gas's own texture. The texture sits half a tile off, which doesn't show as it repeats every tile.
/// </summary>
public sealed class KsGasHaze
{
    private readonly KsVaporHazeMesh _mesh = new();

    /// <summary>
    ///     The chunks that have the gas. Their tiles are at the same place in <see cref="_opacities"/>, which only grows.
    /// </summary>
    private readonly List<Vector2i> _chunks = new();

    private readonly List<Vector4[]> _opacities = new();

    /// <param name="view">What is on screen, in tiles.</param>
    public void Begin(Box2 view)
    {
        _mesh.Begin(view);
        _chunks.Clear();
    }

    public bool IsVisible(Vector2i chunkIndex)
    {
        return _mesh.IsVisible(chunkIndex);
    }

    /// <returns>The tiles of a chunk that has the gas, all clear, to fill in.</returns>
    public Vector4[] AddChunk(Vector2i chunkIndex)
    {
        _chunks.Add(chunkIndex);
        _mesh.Include(chunkIndex);
        if (_opacities.Count < _chunks.Count)
            _opacities.Add(new Vector4[KsVaporHazeChunk.Size * KsVaporHazeChunk.Size]);

        var opacities = _opacities[_chunks.Count - 1];
        Array.Clear(opacities);
        return opacities;
    }

    /// <param name="edges">What stops haze on the grid, by chunk, or null for nothing.</param>
    /// <param name="sight">From where it is seen, or null if nothing is hidden from there.</param>
    public void Draw(DrawingHandleWorld handle, Texture texture, Dictionary<Vector2i, KsHazeEdgeChunk>? edges, KsHazeSight? sight)
    {
        if (!_mesh.Prepare())
            return;

        for (var i = 0; i < _chunks.Count; i++)
        {
            _mesh.SetSamples(_chunks[i], _opacities[i]);
        }

        _mesh.SetEdges(edges);
        _mesh.SetSight(sight);

        var uv = new Box2(0f, 0f, 1f, 1f);
        if (texture is AtlasTexture atlasTexture)
        {
            texture = atlasTexture.SourceTexture;
            var region = atlasTexture.SubRegion;
            uv = new Box2(
                region.Left / texture.Width,
                (texture.Height - region.Bottom) / texture.Height,
                region.Right / texture.Width,
                (texture.Height - region.Top) / texture.Height);
        }

        while (_mesh.BuildBatch(1f, uv))
        {
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, texture, _mesh.Indices.AsSpan(0, _mesh.IndexCount), _mesh.Vertices.AsSpan(0, _mesh.VertexCount));
        }
    }
}
