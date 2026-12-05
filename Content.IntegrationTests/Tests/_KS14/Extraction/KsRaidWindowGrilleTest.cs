#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Procedural;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A raid's window flanks come as a grille with a reinforced window: generates a dungeon whose flanks use the
///         flank table the raid configs use, and checks that every window stands on a grille, none is a plain window, and
///         there were enough of them for that to mean something.
/// </summary>
[TestFixture]
public sealed class KsRaidWindowGrilleTest : GameTest
{
    // Generation is time-sliced across ticks; a generous cap, not a tuned wait.
    private const int MaxTicks = 20000;

    private const int MinimumWindows = 10;

    private readonly ProtoId<DungeonConfigPrototype> _config = "KsTestRaidWindowGrille";

    [TestPrototypes]
    private const string Prototypes = @"
- type: dungeonConfig
  id: KsTestRaidWindowGrille
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - Bucket
    - Wow
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    extraEntranceChance: 1
    maxEntrancesPerRoom: 4
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsRaidAirlock
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsRaidFlankWindow
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
";

    private readonly EntProtoId _grille = "Grille";

    private readonly EntProtoId _plainWindow = "Window";

    private readonly EntProtoId _reinforcedWindow = "ReinforcedWindow";

    [Test]
    public async Task EveryFlankWindowIsReinforcedAndHeldByAGrille()
    {
        var mapSystem = Server.System<MapSystem>();
        var dungeonSystem = Server.System<DungeonSystem>();
        var config = SProtoMan.Index(_config);
        var windowCount = 0;

        foreach (var seed in new[] { 1, 2, 3 })
        {
            EntityUid mapUid = default;
            Task<List<Dungeon>>? task = null;

            await Server.WaitPost(() =>
            {
                mapUid = mapSystem.CreateMap(out _, runMapInit: false);
                var grid = SEntMan.EnsureComponent<MapGridComponent>(mapUid);
                task = dungeonSystem.GenerateDungeonAsync(config, mapUid, grid, Vector2i.Zero, seed);
            });

            for (var ticks = 0; ticks < MaxTicks && !task!.IsCompleted; ticks++)
                await Pair.RunTicksSync(1);

            Assert.That(task!.IsCompleted, Is.True, $"seed {seed}: generation did not finish");
            await task;
            await Pair.RunTicksSync(2);

            await Server.WaitAssertion(() =>
            {
                var grillesAt = new HashSet<Vector2i>();
                var windowsAt = new List<Vector2i>();
                var plainWindows = 0;
                var grid = SEntMan.GetComponent<MapGridComponent>(mapUid);

                var children = SEntMan.GetComponent<TransformComponent>(mapUid).ChildEnumerator;
                while (children.MoveNext(out var child))
                {
                    var prototype = SEntMan.GetComponent<MetaDataComponent>(child).EntityPrototype?.ID;
                    var tile = mapSystem.TileIndicesFor(mapUid, grid, SEntMan.GetComponent<TransformComponent>(child).Coordinates);

                    if (prototype == _grille.Id)
                        grillesAt.Add(tile);
                    else if (prototype == _reinforcedWindow.Id)
                        windowsAt.Add(tile);
                    else if (prototype == _plainWindow.Id)
                        plainWindows++;
                }

                Assert.That(plainWindows, Is.Zero, $"seed {seed}: a flank holds a plain window");
                foreach (var tile in windowsAt)
                {
                    Assert.That(grillesAt, Does.Contain(tile), $"seed {seed}: the window at {tile} has no grille");
                }

                windowCount += windowsAt.Count;
            });

            await Server.WaitPost(() => SEntMan.DeleteEntity(mapUid));
        }

        Assert.That(windowCount, Is.GreaterThan(MinimumWindows), "too few flank windows to say anything");
    }
}
