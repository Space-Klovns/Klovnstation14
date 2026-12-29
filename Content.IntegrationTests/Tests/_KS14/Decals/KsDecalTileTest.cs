#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Decals;
using Content.Shared.Decals;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Decals;

/// <summary>
///     That a decal goes when the tile under its middle does, and only then. Its position is that of its south-west corner,
///         which is on another tile's edge or even on another tile.
/// </summary>
[TestFixture]
[TestOf(typeof(DecalSystem))]
public sealed class KsDecalTileTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: decal
  id: KsDecalTileTestDecal
  sprite:
    sprite: Decals/bricktile.rsi
    state: dark_box
";

    private readonly ProtoId<DecalPrototype> _decalPrototype = "KsDecalTileTestDecal";

    private static readonly Vector2i[] Square = [new(0, 0), new(1, 0), new(0, 1), new(1, 1)];

    // Without its corner this is an arm to the north, which stays the old grid, and one tile to the west, which splits off.
    private static readonly Vector2i[] Corner = [new(0, 0), new(-1, 0), new(0, 1), new(0, 2), new(0, 3)];

    // Laid square on the tile, and scribbled near two of its corners
    private static readonly Vector2[] Offsets = [Vector2.Zero, new(-0.4f, -0.3f), new(0.3f, 0.4f)];

    private static readonly TestCaseData[] Shapes =
    [
        new TestCaseData(Square, 1).SetName("RemovingATileKeepsDecalsNextToIt(square)"),
        new TestCaseData(Corner, 2).SetName("RemovingATileKeepsDecalsNextToIt(splitting corner)"),
    ];

    [TestCaseSource(nameof(Shapes))]
    public async Task RemovingATileKeepsDecalsNextToIt(Vector2i[] tiles, int grids)
    {
        var testMap = await Pair.CreateTestMap();
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var decalSystem = server.System<DecalSystem>();
            var grid = testMap.Grid;
            foreach (var indices in tiles)
            {
                mapSystem.SetTile(grid, indices, new Tile(1));
                foreach (var offset in Offsets)
                {
                    var decal = new Decal(indices + offset, _decalPrototype, null, Angle.Zero, 0, false);
                    Assert.That(decalSystem.TryAddDecal(decal, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, indices), out _));
                }
            }

            mapSystem.SetTile(grid, Vector2i.Zero, Tile.Empty);

            var pieces = new List<Entity<MapGridComponent>>();
            var query = server.EntMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
            while (query.MoveNext(out var gridUid, out var gridComponent, out var transformComponent))
            {
                if (transformComponent.MapID == testMap.MapId)
                    pieces.Add((gridUid, gridComponent));
            }

            Assert.That(pieces, Has.Count.EqualTo(grids), "precondition: the grid didn't split as meant");

            var decals = 0;
            foreach (var piece in pieces)
            {
                foreach (var tile in mapSystem.GetAllTiles(piece.Owner, piece.Comp))
                {
                    var here = decalSystem.GetDecalsIntersecting(piece.Owner, Box2.UnitCentered.Translated(tile.GridIndices));
                    Assert.That(here, Has.Count.EqualTo(Offsets.Length), $"The tile now at {tile.GridIndices} lost decals, or got another's.");
                }

                decals += decalSystem.GetDecalsIntersecting(piece.Owner, new Box2(-10f, -10f, 10f, 10f)).Count;
            }

            Assert.That(decals, Is.EqualTo((tiles.Length - 1) * Offsets.Length), "A decal is on no tile.");
        });
    }
}
