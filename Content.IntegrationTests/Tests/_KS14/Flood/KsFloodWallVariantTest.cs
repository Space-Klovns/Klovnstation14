#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.IconSmoothing;
using Content.Shared._KS14.IconSmoothing;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestOf(typeof(KsSmoothVariantsSystem))]
public sealed class KsFloodWallVariantTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private const int Side = 4;

    [TestCase("KsFloodWall")]
    [TestCase("KsFloodReinforcedWall")]
    public async Task WallsDrawTheVariantOfTheTileTheyStandOn(string prototype)
    {
        var walls = new Dictionary<Vector2i, EntityUid>();
        await Server.WaitPost(() =>
        {
            // Away from the player, with a spare column to move a wall to. The floor reaches down to the player's own,
            // or each tile would split off into a grid of its own as it was laid.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x <= Side; x++)
            for (var y = 0; y < Side + 5; y++)
                mapSystem.SetTile(MapData.Grid, new Vector2i(x, y), MapData.Tile.Tile);

            for (var x = 0; x < Side; x++)
            for (var y = 0; y < Side; y++)
            {
                var tile = new Vector2i(x, y + 5);
                walls[tile] = SEntMan.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, tile));
            }
        });
        await RunTicks(15);

        await Client.WaitAssertion(() =>
        {
            var used = new HashSet<string>();
            foreach (var (tile, uid) in walls)
                used.Add(AssertDraws(uid, tile));
            Assert.That(used, Has.Count.GreaterThan(1), "Every wall drew the same variant.");
        });

        // Find a tile to move the first wall to that has another variant than its own.
        var from = new Vector2i(0, 5);
        var moved = walls[from];
        var to = from;
        await Client.WaitPost(() =>
        {
            var component = CEntMan.GetComponent<KsSmoothVariantsComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(moved)));
            var count = component.Bases.Count;
            to = Enumerable.Range(5, Side).Select(y => new Vector2i(Side, y))
                .First(tile => KsSmoothVariantsSystem.PickVariant(tile, count) != KsSmoothVariantsSystem.PickVariant(from, count));
        });

        await Server.WaitPost(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            transformSystem.Unanchor(moved);
            transformSystem.SetCoordinates(moved,
                SEntMan.System<SharedMapSystem>().GridTileToLocal(MapData.Grid, MapData.Grid.Comp, to));
            Assert.That(transformSystem.AnchorEntity(moved), Is.True);
        });
        await RunTicks(15);
        await Client.WaitAssertion(() => AssertDraws(moved, to));
    }

    // The variant must be the tile's own on all four corners, with no layers left over from another.
    private string AssertDraws(EntityUid serverUid, Vector2i tile)
    {
        var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
        var bases = CEntMan.GetComponent<KsSmoothVariantsComponent>(uid).Bases;
        var expected = bases[KsSmoothVariantsSystem.PickVariant(tile, bases.Count)];
        var states = CEntMan.GetComponent<SpriteComponent>(uid).AllLayers.Select(layer => layer.RsiState.Name!).ToArray();
        Assert.That(states, Has.Length.EqualTo(4));
        // The last character is the corner's fill.
        Assert.That(states.Select(state => state[..^1]), Is.All.EqualTo(expected), $"Wall at {tile}.");
        return expected;
    }

    [Test]
    public void VariantsDoNotLineUpIntoStripes()
    {
        const int count = 4;
        var picks = new int[16, 16];
        for (var x = 0; x < 16; x++)
        for (var y = 0; y < 16; y++)
            picks[x, y] = KsSmoothVariantsSystem.PickVariant(new Vector2i(x - 8, y - 8), count);

        for (var i = 0; i < 16; i++)
        {
            var index = i;
            Assert.That(Enumerable.Range(0, 16).Select(j => picks[index, j]).Distinct().Count(), Is.GreaterThan(2), "column");
            Assert.That(Enumerable.Range(0, 16).Select(j => picks[j, index]).Distinct().Count(), Is.GreaterThan(2), "row");
        }

        // Nor along either diagonal, which a sum or difference of the coordinates would give.
        for (var offset = 0; offset < 8; offset++)
        {
            var start = offset;
            Assert.That(Enumerable.Range(0, 8).Select(j => picks[start + j, j]).Distinct().Count(), Is.GreaterThan(1), "diagonal");
            Assert.That(Enumerable.Range(0, 8).Select(j => picks[start + j, 15 - j]).Distinct().Count(), Is.GreaterThan(1), "diagonal");
        }

        for (var variant = 0; variant < count; variant++)
        {
            var wanted = variant;
            Assert.That(picks.Cast<int>().Count(pick => pick == wanted), Is.InRange(40, 90), $"variant {variant}");
        }
    }
}
