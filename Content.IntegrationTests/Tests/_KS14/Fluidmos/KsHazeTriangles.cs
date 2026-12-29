#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Reads what <see cref="KsVaporHazeMesh"/> draws, as nothing is drawn in a test.
/// </summary>
public static class KsHazeTriangles
{
    private static readonly Box2 View = new(-20f, -20f, 20f, 20f);

    /// <returns>Every triangle, corner by corner.</returns>
    public static List<DrawVertexUV2DColor> Build(Dictionary<Vector2i, KsVaporHazeFade> fades, Dictionary<Vector2i, KsHazeEdgeChunk>? edges, float maximumOpacity = 1f, KsHazeSight? sight = null)
    {
        var mesh = new KsVaporHazeMesh();
        var vertices = new List<DrawVertexUV2DColor>();
        if (!mesh.Gather(fades, View))
            return vertices;

        mesh.SetEdges(edges);
        mesh.SetSight(sight);
        while (mesh.BuildBatch(maximumOpacity))
        {
            vertices.AddRange(mesh.Indices.Take(mesh.IndexCount).Select(index => mesh.Vertices[index]));
        }

        return vertices;
    }

    /// <summary>
    ///     What the triangles over a point come to there, with the color of the last. The point must not be on a triangle's side.
    /// </summary>
    public static Vector4 At(List<DrawVertexUV2DColor> vertices, float x, float y)
    {
        var point = new Vector2(x, y);
        var haze = Vector4.Zero;
        for (var i = 0; i < vertices.Count; i += 3)
        {
            var (first, second, third) = (vertices[i], vertices[i + 1], vertices[i + 2]);
            var area = Cross(second.Position - first.Position, third.Position - first.Position);
            if (area == 0f)
                continue;

            var secondShare = Cross(point - first.Position, third.Position - first.Position) / area;
            var thirdShare = Cross(second.Position - first.Position, point - first.Position) / area;
            if (secondShare < 0f || thirdShare < 0f || secondShare + thirdShare > 1f)
                continue;

            var color = first.Color.RGBA * (1f - secondShare - thirdShare) + second.Color.RGBA * secondShare + third.Color.RGBA * thirdShare;
            haze = color with { W = haze.W + color.W };
        }

        return haze;
    }

    private static float Cross(Vector2 first, Vector2 second)
    {
        return first.X * second.Y - first.Y * second.X;
    }
}
