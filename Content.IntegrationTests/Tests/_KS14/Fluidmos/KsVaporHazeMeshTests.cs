#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     The parts of the haze that need no game: what one tile is sent as, and the triangles it is drawn with.
/// </summary>
[TestOf(typeof(KsVaporHazeMesh))]
public sealed class KsVaporHazeMeshTests
{
    private const float MaximumOpacity = 0.5f;
    private static readonly Box2 View = new(-20f, -20f, 20f, 20f);

    private static Dictionary<Vector2i, KsVaporHazeFade> Shown(params (Vector2i Tile, Color Color, float Thickness)[] tiles)
    {
        var fades = new Dictionary<Vector2i, KsVaporHazeFade>();
        foreach (var chunkTiles in tiles.GroupBy(tile => KsVaporHazeChunk.GetIndex(tile.Tile)))
        {
            var chunk = new KsVaporHazeChunk(chunkTiles.Key);
            foreach (var (tile, color, thickness) in chunkTiles)
            {
                chunk.Tiles[chunk.GetTileIndex(tile)] = default(KsVaporHazeTile).ChangeTo(color, thickness);
            }

            var fade = new KsVaporHazeFade();
            fade.SetTarget(chunk);
            fade.Advance(1f);
            fades[chunk.Index] = fade;
        }

        return fades;
    }

    private static List<DrawVertexUV2DColor> Build(Dictionary<Vector2i, KsVaporHazeFade> fades)
    {
        return KsHazeTriangles.Build(fades, null, MaximumOpacity);
    }

    [Test]
    public void AValueBetweenTwoStepsIsNotSentAgain()
    {
        const float step = 1f / KsVaporHazeTile.Levels;
        var haze = default(KsVaporHazeTile).ChangeTo(Color.Red, 5.4f * step);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(haze.ChangeTo(Color.Red, 5.6f * step), Is.EqualTo(haze), "Vapor hovering between two steps is sent for as long as it does.");
            Assert.That(haze.ChangeTo(Color.Red, 6f * step).Thickness, Is.EqualTo(6), "A whole step is not sent.");
            Assert.That(default(KsVaporHazeTile).ChangeTo(Color.Red, 0.01f * step).Thickness, Is.EqualTo(1), "Haze that is there is sent as none.");
            Assert.That(haze.ChangeTo(Color.Red, 0f).Thickness, Is.EqualTo(1), "Haze that is there is sent as none.");
        }
    }

    /// <summary>
    ///     A single tile thins out evenly to the middles of the tiles around it, in its own color, never past the most it may
    ///         hide. Across the corner of four chunks, where neighbors are easiest to lose.
    /// </summary>
    [Test]
    public void ATileFadesIntoItsNeighborsInItsOwnColor()
    {
        var tile = new Vector2i(0, 0);
        var vertices = Build(Shown((tile, Color.Red, 1f)));
        var center = new Vector2(0.5f, 0.5f);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(vertices, Has.Count.EqualTo(4 * 12), "A tile is not drawn into all of its neighbors.");
            foreach (var vertex in vertices)
            {
                var distance = Vector2.Abs(vertex.Position - center);
                var expected = distance == Vector2.Zero ? 1f : distance is { X: < 1f, Y: < 1f } ? 0.25f : 0f;
                Assert.That(vertex.Color.A, Is.EqualTo(expected * MaximumOpacity).Within(0.001f), $"Wrong opacity at {vertex.Position}.");
                Assert.That(vertex.Color.WithAlpha(1f), Is.EqualTo(Color.Red), $"The haze changes color at {vertex.Position}.");
            }
        }
    }

    [Test]
    public void NeighborsBlendWithoutASeam()
    {
        // On both sides of a chunk's edge.
        var vertices = Build(Shown((new Vector2i(7, 3), Color.Red, 1f), (new Vector2i(8, 3), Color.Blue, 1f)));
        var between = vertices.Where(vertex => vertex.Position == new Vector2(8f, 4f)).ToList();
        Assert.That(between, Is.Not.Empty, "Nothing is drawn between two chunks.");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(between[0].Color.R, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(between[0].Color.B, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(vertices.Max(vertex => vertex.Color.A), Is.EqualTo(MaximumOpacity).Within(0.001f));
        }
    }

    [Test]
    public void AFullScreenIsDrawnInBatchesWithoutAllocating()
    {
        var tiles = new List<(Vector2i, Color, float)>();
        for (var x = -20; x < 20; x++)
        {
            for (var y = -20; y < 20; y++)
            {
                tiles.Add((new Vector2i(x, y), Color.Red, 1f));
            }
        }

        var fades = Shown(tiles.ToArray());
        var mesh = new KsVaporHazeMesh();
        long Run()
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            mesh.Gather(fades, View);
            while (mesh.BuildBatch(MaximumOpacity))
            {
            }

            return GC.GetAllocatedBytesForCurrentThread() - start;
        }

        Run();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Run(), Is.Zero, "Drawing haze allocates.");
            // Middles of 40 by 40 tiles, and what is between them.
            Assert.That(Build(fades).Where(vertex => vertex.Color.A > 0.49f).Select(vertex => vertex.Position).Distinct().Count(), Is.EqualTo(40 * 40 + 39 * 39),
                "Cells went missing between batches.");
        }
    }

    [Test]
    public void HazeFadesInsteadOfPopping()
    {
        var chunk = new KsVaporHazeChunk(Vector2i.Zero);
        chunk.Tiles[0] = default(KsVaporHazeTile).ChangeTo(Color.Red, 1f);
        var fade = new KsVaporHazeFade();
        fade.SetTarget(chunk);
        fade.Advance(0.5f);
        Assert.That(fade.Shown[0], Is.EqualTo(new Vector4(1f, 0f, 0f, 0.5f)), "New haze pops up.");

        fade.SetTarget(null);
        fade.Advance(0.5f);
        Assert.That(fade.Shown[0], Is.EqualTo(new Vector4(1f, 0f, 0f, 0.25f)), "Haze that is gone pops away.");
        for (var i = 0; i < 100 && !fade.Done; i++)
        {
            fade.Advance(0.5f);
        }

        Assert.That(fade.Shown[0].W, Is.Zero, "Haze that is gone never finishes fading.");
    }

    /// <summary>
    ///     So a pattern on it goes on from cell to cell, and turns and moves with the grid.
    /// </summary>
    [Test]
    public void WithoutAPartOfOneTheTextureLiesOverTheGrid()
    {
        foreach (var vertex in Build(Shown((new Vector2i(7, 3), Color.Red, 1f), (new Vector2i(-9, 3), Color.Blue, 1f))))
        {
            Assert.That(vertex.UV, Is.EqualTo(vertex.Position));
        }
    }

    /// <summary>
    ///     A gas drawn as haze has its texture upright and whole on every cell, from its own part of an atlas.
    /// </summary>
    [Test]
    public void ATextureLiesWholeOnEveryCell()
    {
        var region = new Box2(0.25f, 0.5f, 0.5f, 0.75f);
        var mesh = new KsVaporHazeMesh();
        Assert.That(mesh.Gather(Shown((Vector2i.Zero, Color.White, 1f)), View));
        Assert.That(mesh.BuildBatch(1f, region));
        for (var i = 0; i < mesh.VertexCount; i += 5)
        {
            var origin = mesh.Vertices[i].Position;
            for (var vertex = i; vertex < i + 5; vertex++)
            {
                Assert.That(mesh.Vertices[vertex].UV, Is.EqualTo(region.BottomLeft + (mesh.Vertices[vertex].Position - origin) * region.Size));
            }
        }
    }
}
