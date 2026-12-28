using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.Movement.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A juke picks its own way, with no path to keep it on the floor, so steering keeps it from stepping off the edge.
/// </summary>
[TestOf(typeof(NPCSteeringSystem))]
public sealed class KsNpcJukeFootingTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Walker = "KsJukeFootingTestWalker";
    private const string Drifter = "KsJukeFootingTestDrifter";
    private const string Flier = "KsJukeFootingTestFlier";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsJukeFootingTestWalker
  components:
  - type: InputMover
  - type: MobMover
  - type: MovementSpeedModifier

- type: entity
  parent: KsJukeFootingTestWalker
  id: KsJukeFootingTestDrifter
  components:
  - type: MovementAlwaysTouching

- type: entity
  parent: KsJukeFootingTestWalker
  id: KsJukeFootingTestFlier
  components:
  - type: MovementIgnoreGravity
";

    /// <summary>
    ///     On a single tile of floor, a juke has nowhere to go: it stays, unless what jukes needs no floor, or another
    ///         grid's floor is all round it.
    /// </summary>
    [TestCase(Walker, false, false)]
    [TestCase(Walker, true, true)]
    [TestCase(Drifter, false, true)]
    [TestCase(Flier, false, true)]
    public async Task TestJukeStaysOnTheFloor(string mob, bool otherGridAround, bool stepsOff)
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            var gridEntity = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, Vector2i.Zero, Vector2i.Zero);

            if (otherGridAround)
            {
                var mapSystem = entManager.System<SharedMapSystem>();
                var otherGridEntity = mapSystem.CreateGridEntity(map.MapId);
                var tiles = new List<(Vector2i, Tile)>();
                for (var x = -1; x <= 1; x++)
                {
                    for (var y = -1; y <= 1; y++)
                    {
                        if (x != 0 || y != 0)
                            tiles.Add((new Vector2i(x, y), new Tile(tileDefinitionManager["Plating"].TileId)));
                    }
                }

                mapSystem.SetTiles(otherGridEntity.Owner, otherGridEntity.Comp, tiles);
            }

            npcUid = SpawnAt(entManager, mob, gridEntity.Owner, 0, 0);
        });

        await StartJuking(entManager, npcUid);

        var steppedOff = false;

        for (var i = 0; i < 90; i += 2)
        {
            await Pair.RunTicksSync(2);
            await Pair.Server.WaitPost(() =>
                steppedOff |= transformSystem.GetWorldPosition(npcUid).Floored() != Vector2i.Zero);
        }

        Assert.That(steppedOff, Is.EqualTo(stepsOff));
    }

    /// <summary>
    ///     On a strip of floor it goes along the strip and never off its side, also while what it calls up is turned from the
    ///         grid's, as it is after crossing onto a grid at another angle.
    /// </summary>
    [TestCase(0)]
    [TestCase(90)]
    [TestCase(180)]
    public async Task TestJukeGoesAlongAStrip(int moverDegrees)
    {
        const int halfLength = 20;

        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = Pair.Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid npcUid = default;

        await Pair.Server.WaitPost(() =>
        {
            var gridEntity = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-halfLength, 0), new Vector2i(halfLength, 0));
            npcUid = SpawnAt(entManager, Walker, gridEntity.Owner, 0, 0);

            var inputMoverComponent = entManager.GetComponent<InputMoverComponent>(npcUid);
            inputMoverComponent.RelativeRotation = inputMoverComponent.TargetRelativeRotation = Angle.FromDegrees(moverDegrees);
        });

        await StartJuking(entManager, npcUid);

        var visited = new HashSet<Vector2i>();

        for (var i = 0; i < 300; i += 2)
        {
            await Pair.RunTicksSync(2);
            await Pair.Server.WaitPost(() =>
                visited.Add(entManager.System<SharedTransformSystem>().GetWorldPosition(npcUid).Floored()));
        }

        Assert.Multiple(() =>
        {
            Assert.That(visited, Has.All.Matches<Vector2i>(tile => tile.Y == 0), "it should not step off the side");
            Assert.That(visited, Has.Count.GreaterThan(1), "it should juke along the strip");
        });
    }

    private async Task StartJuking(IEntityManager entManager, EntityUid npcUid)
    {
        await Pair.RunTicksSync(5);

        await Pair.Server.WaitPost(() =>
        {
            entManager.EnsureComponent<NPCJukeComponent>(npcUid).JukeType = JukeType.AdjacentTile;
            entManager.System<NPCSteeringSystem>().Register(npcUid, entManager.GetComponent<TransformComponent>(npcUid).Coordinates);
            entManager.System<NPCSystem>().WakeNPC(npcUid, entManager.GetComponent<HTNComponent>(npcUid));
        });
    }
}
