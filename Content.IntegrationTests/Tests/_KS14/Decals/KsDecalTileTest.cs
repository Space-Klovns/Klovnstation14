#nullable enable
using System.Collections.Generic;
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
///     That a decal goes only when the tile under it does. One painted on a tile lies on its south-west corner, which its
///         neighbours share.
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
                Assert.That(decalSystem.TryAddDecal(_decalPrototype, new EntityCoordinates(grid.Owner, indices), out _));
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
                    Assert.That(here, Has.Count.EqualTo(1), $"The tile now at {tile.GridIndices} lost its decal, or got another's.");
                }

                decals += decalSystem.GetDecalsIntersecting(piece.Owner, new Box2(-10f, -10f, 10f, 10f)).Count;
            }

            Assert.That(decals, Is.EqualTo(tiles.Length - 1), "A decal is on no tile.");
        });
    }
}
