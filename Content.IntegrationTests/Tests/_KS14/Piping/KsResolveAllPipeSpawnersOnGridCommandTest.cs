#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Piping.Shaping;
using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Coordinates;
using Content.Shared.NodeContainer;
using Robust.Server.Console;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Piping;

/// <summary>
///     The resolve-on-grid command replaces one grid's pipe spawners with pipes at once, on an uninitialised map, and
///     only an admin may run it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsResolveAllPipeSpawnersOnGridCommand))]
public sealed class KsResolveAllPipeSpawnersOnGridCommandTest : GameTest
{
    private const string CommandName = "ksresolveallpipespawnersongrid";

    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MarkerBase
  id: KsTestResolveCommandPipeSpawner
  components:
  - type: KsPipeShapeSpawner
    prototypes:
      Half: GasPipeHalf
      Straight: GasPipeStraight
      Bend: GasPipeBend
      TJunction: GasPipeTJunction
      Fourway: GasPipeFourway
";

    // Not static: this id only exists in the test YAML above.
    private readonly EntProtoId _spawner = "KsTestResolveCommandPipeSpawner";

    private EntityUid _mapUid;
    private MapId _mapId;
    private Entity<MapGridComponent> _grid;
    private Entity<MapGridComponent> _otherGrid;

    private async Task CreateMapWithTwoGrids()
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            _mapUid = mapSystem.CreateMap(out _mapId, runMapInit: false);
            _grid = mapSystem.CreateGridEntity(_mapId);
            _otherGrid = mapSystem.CreateGridEntity(_mapId);
            foreach (var grid in new[] { _grid, _otherGrid })
            {
                for (var x = -2; x <= 2; x++)
                {
                    for (var y = -2; y <= 2; y++)
                    {
                        mapSystem.SetTile(grid, new Vector2i(x, y), new Tile(1));
                    }
                }
            }
        });
    }

    public override async Task DoTeardown()
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            if (server.EntMan.EntityExists(_mapUid))
                server.EntMan.DeleteEntity(_mapUid);
        });

        await base.DoTeardown();
    }

    private List<Node> PipeNodes(EntityUid gridUid, int x, int y)
    {
        var server = Pair.Server;
        var nodes = new List<Node>();
        var enumerator = server.System<SharedMapSystem>().GetAnchoredEntities((gridUid, server.EntMan.GetComponent<MapGridComponent>(gridUid)), new Vector2i(x, y));
        while (enumerator.MoveNext(out var uid))
        {
            if (server.EntMan.TryGetComponent(uid, out NodeContainerComponent? nodeContainer))
                nodes.AddRange(nodeContainer.Nodes.Values.Where(node => node is IPipeNode));
        }

        return nodes;
    }

    private int SpawnerCount(EntityUid gridUid)
    {
        var server = Pair.Server;
        var count = 0;
        var query = server.EntMan.AllEntityQueryEnumerator<KsPipeShapeSpawnerComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transformComponent))
        {
            if (transformComponent.GridUid == gridUid)
                count++;
        }

        return count;
    }

    [Test]
    public async Task ResolvesOnlyTheNamedGridWithoutInitialisingTheMap()
    {
        var server = Pair.Server;
        await CreateMapWithTwoGrids();

        // A row of three on the named grid, one lone marker on the other.
        await server.WaitPost(() =>
        {
            foreach (var x in new[] { 0, 1, 2 })
            {
                server.EntMan.SpawnAttachedTo(_spawner, _grid.Owner.ToCoordinates(x + 0.5f, 0.5f));
            }

            server.EntMan.SpawnAttachedTo(_spawner, _otherGrid.Owner.ToCoordinates(0.5f, 0.5f));
        });

        var consoleHost = server.ResolveDependency<IConsoleHost>();
        var gridNet = server.EntMan.GetNetEntity(_grid.Owner);
        await server.WaitPost(() => consoleHost.ExecuteCommand($"{CommandName} {gridNet}"));
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(SpawnerCount(_grid.Owner), Is.EqualTo(0), "The markers on the named grid weren't replaced.");
            Assert.That(SpawnerCount(_otherGrid.Owner), Is.EqualTo(1), "A spawner on another grid was touched.");
            Assert.That(PipeNodes(_otherGrid.Owner, 0, 0), Is.Empty, "A pipe appeared on another grid.");

            var left = PipeNodes(_grid.Owner, 0, 0);
            var middle = PipeNodes(_grid.Owner, 1, 0);
            var right = PipeNodes(_grid.Owner, 2, 0);
            Assert.That(left, Has.Count.EqualTo(1), "No pipe where the marker was.");
            Assert.That(middle, Has.Count.EqualTo(1));
            Assert.That(right, Has.Count.EqualTo(1));
            Assert.That(left[0].NodeGroup, Is.Not.Null);
            Assert.That(right[0].NodeGroup, Is.SameAs(left[0].NodeGroup), "The resolved pipes aren't one connected net.");

            Assert.That(server.System<SharedMapSystem>().IsInitialized(_mapUid), Is.False,
                "The command must not initialise the map.");
        });
    }

    [Test]
    public async Task OnlyAdminsMayRunIt()
    {
        var player = await Server.AddDummySession();
        var conGroupController = Server.ResolveDependency<IConGroupController>();

        await Server.WaitAssertion(() =>
        {
            Assert.That(conGroupController.CanCommand(player, CommandName), Is.False,
                $"a player without admin rights must not be able to run {CommandName}");
            Assert.That(conGroupController.CanCommand(ServerSession!, CommandName), Is.True,
                $"an admin must be able to run {CommandName}");
        });
    }
}
