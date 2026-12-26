#nullable enable
using System.Linq;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Which walls the Flood's own ones draw themselves joined to.
/// </summary>
public sealed class KsFloodWallSmoothingTest : KsFloodFeedbackTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId ReinforcedWall = "KsFloodReinforcedWall";
    private static readonly EntProtoId StationWall = "WallSolid";

    [Test]
    public async Task ReinforcedWallsJoinOnlyEachOther()
    {
        await AssertJoined(Wall, ReinforcedWall, row: 5, joined: false);
        await AssertJoined(StationWall, ReinforcedWall, row: 7, joined: false);
        await AssertJoined(ReinforcedWall, ReinforcedWall, row: 9, joined: true);
        await AssertJoined(Wall, Wall, row: 11, joined: true);
        await AssertJoined(Wall, StationWall, row: 13, joined: true);
    }

    // Each pair stands in a row of its own, with an empty one between it and the next.
    private async Task AssertJoined(EntProtoId left, EntProtoId right, int row, bool joined)
    {
        EntityUid leftUid = default, rightUid = default;
        await Server.WaitPost(() =>
        {
            // The floor reaches down to the player's own, or it would split off into a grid of its own.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var y = 0; y <= row; y++)
            for (var x = 0; x < 2; x++)
                mapSystem.SetTile(MapData.Grid, new Vector2i(x, y), MapData.Tile.Tile);

            leftUid = SEntMan.SpawnAtPosition(left, mapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, new Vector2i(0, row)));
            rightUid = SEntMan.SpawnAtPosition(right, mapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, new Vector2i(1, row)));
        });
        await RunTicks(15);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(IsJoined(leftUid), Is.EqualTo(joined), $"{left}, beside {right}.");
                Assert.That(IsJoined(rightUid), Is.EqualTo(joined), $"{right}, beside {left}.");
            });
        });
    }

    // The number a corner's state ends with is 0 when the corner has no neighbour to join.
    private bool IsJoined(EntityUid serverUid)
    {
        var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
        var states = CEntMan.GetComponent<SpriteComponent>(uid).AllLayers.Take(4).Select(layer => layer.RsiState.Name!).ToArray();
        Assert.That(states, Has.Length.EqualTo(4));
        return states.Any(state => state[^1] != '0');
    }
}
