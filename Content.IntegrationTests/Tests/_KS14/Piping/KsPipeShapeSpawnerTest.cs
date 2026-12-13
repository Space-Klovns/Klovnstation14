#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Piping.Shaping;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Coordinates;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Piping;

/// <summary>
///     <see cref="KsPipeShapeSpawnerSystem"/> turns a layout of markers into connected pipe pieces when the map initialises.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPipeShapeSpawnerSystem))]
public sealed class KsPipeShapeSpawnerTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  abstract: true
  parent: MarkerBase
  id: KsTestPipeShapeSpawnerBase
  components:
  - type: KsPipeShapeSpawner
    prototypes:
      Half: GasPipeHalf
      Straight: GasPipeStraight
      Bend: GasPipeBend
      TJunction: GasPipeTJunction
      Fourway: GasPipeFourway

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerRed
  components:
  - type: KsPipeShapeSpawner
    color: '#ff0000'

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerNeutral

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerGreen
  components:
  - type: KsPipeShapeSpawner
    color: '#00ff00'

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerRedForcedWest
  components:
  - type: KsPipeShapeSpawner
    color: '#ff0000'
    forcedDirections: West

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerBlue
  components:
  - type: KsPipeShapeSpawner
    layer: Secondary
    color: '#0000ff'

- type: entity
  parent: MarkerBase
  id: KsTestPipeShapeSpawnerVentBlue
  components:
  - type: KsPipeShapeSpawner
    terminal: true
    prototypes:
      Half: GasVentPump
    layer: Secondary
    color: '#0000ff'
";

    // Not static: these only exist in the test YAML above, and the linter validates static id fields.
    private readonly EntProtoId _red = "KsTestPipeShapeSpawnerRed";
    private readonly EntProtoId _neutral = "KsTestPipeShapeSpawnerNeutral";
    private readonly EntProtoId _green = "KsTestPipeShapeSpawnerGreen";
    private readonly EntProtoId _redForcedWest = "KsTestPipeShapeSpawnerRedForcedWest";
    private readonly EntProtoId _blue = "KsTestPipeShapeSpawnerBlue";
    private readonly EntProtoId _blueVent = "KsTestPipeShapeSpawnerVentBlue";

    private static readonly EntProtoId StraightPipe = "GasPipeStraight";
    private static readonly EntProtoId PressurePump = "GasPressurePump";
    private static readonly EntProtoId HalfPipeAlt1 = "GasPipeHalfAlt1";

    private static readonly Color Red = Color.FromHex("#ff0000");
    private static readonly Color Blue = Color.FromHex("#0000ff");

    private const PipeDirection N = PipeDirection.North;
    private const PipeDirection S = PipeDirection.South;
    private const PipeDirection W = PipeDirection.West;
    private const PipeDirection E = PipeDirection.East;

    private EntityUid _mapUid;
    private MapId _mapId;
    private Entity<MapGridComponent> _grid;

    /// <summary>
    ///     An uninitialised map with a floored grid, so markers stay markers until <see cref="InitialiseMap"/>.
    /// </summary>
    private async Task CreateUninitialisedMap()
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            _mapUid = mapSystem.CreateMap(out _mapId, runMapInit: false);
            _grid = mapSystem.CreateGridEntity(_mapId);
            for (var x = -4; x <= 6; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    mapSystem.SetTile(_grid, new Vector2i(x, y), new Tile(1));
                }
            }
        });
    }

    private async Task Place(EntProtoId prototype, params (int X, int Y)[] tiles)
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            foreach (var (x, y) in tiles)
            {
                server.EntMan.SpawnAttachedTo(prototype, _grid.Owner.ToCoordinates(x + 0.5f, y + 0.5f));
            }
        });
    }

    /// <summary>
    ///     Initialises the map, then runs ticks for deletions to drain and node groups to form.
    /// </summary>
    private async Task InitialiseMap()
    {
        var server = Pair.Server;
        await server.WaitPost(() => server.System<SharedMapSystem>().InitializeMap(_mapId));
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var query = server.EntMan.AllEntityQueryEnumerator<KsPipeShapeSpawnerComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var xform))
            {
                Assert.That(xform.MapUid, Is.Not.EqualTo(_mapUid), $"Marker {server.EntMan.ToPrettyString(uid)} survived map init.");
            }
        });
    }

    /// <summary>
    ///     The pipe node on a tile, or null when nothing was spawned there. Must be called on the game thread.
    /// </summary>
    private (EntityUid Uid, PipeNode Node)? PipeAt(int x, int y)
    {
        var server = Pair.Server;
        var found = new List<(EntityUid, PipeNode)>();
        var enumerator = server.System<SharedMapSystem>().GetAnchoredEntities(_grid, new Vector2i(x, y));
        while (enumerator.MoveNext(out var uid))
        {
            if (!server.EntMan.TryGetComponent(uid, out NodeContainerComponent? nodeContainer))
                continue;

            found.AddRange(nodeContainer.Nodes.Values.OfType<PipeNode>().Select(node => (uid.Value, node)));
        }

        Assert.That(found, Has.Count.LessThanOrEqualTo(1), $"More than one pipe node at ({x}, {y}).");
        return found.Count == 0 ? null : found[0];
    }

    private PipeDirection DirectionAt(int x, int y)
    {
        var pipe = PipeAt(x, y);
        Assert.That(pipe, Is.Not.Null, $"Nothing was spawned at ({x}, {y}).");
        return pipe!.Value.Node.CurrentPipeDirection;
    }

    /// <summary>
    ///     Halves, straights, bends, T-junctions and a fourway, each rotated to its neighbours, forming one network.
    /// </summary>
    [Test]
    public async Task ShapesFollowNeighbours()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        //  y=2   .  R  .        R  .
        //  y=1   R  R  R        R  .
        //  y=0   .  R  .        R  R
        //  y=-1  R  R  R
        //       x=-1 0 1       x=3 4
        await Place(_red, (0, 2), (-1, 1), (0, 1), (1, 1), (0, 0), (-1, -1), (0, -1), (1, -1));
        await Place(_red, (3, 2), (3, 1), (3, 0), (4, 0));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 2), Is.EqualTo(S));
            Assert.That(DirectionAt(-1, 1), Is.EqualTo(E));
            Assert.That(DirectionAt(0, 1), Is.EqualTo(N | S | E | W));
            Assert.That(DirectionAt(1, 1), Is.EqualTo(W));
            Assert.That(DirectionAt(0, 0), Is.EqualTo(N | S));
            Assert.That(DirectionAt(-1, -1), Is.EqualTo(E));
            Assert.That(DirectionAt(0, -1), Is.EqualTo(N | E | W));
            Assert.That(DirectionAt(1, -1), Is.EqualTo(W));

            Assert.That(DirectionAt(3, 2), Is.EqualTo(S));
            Assert.That(DirectionAt(3, 1), Is.EqualTo(N | S));
            Assert.That(DirectionAt(3, 0), Is.EqualTo(N | E));
            Assert.That(DirectionAt(4, 0), Is.EqualTo(W));

            Assert.That(server.EntMan.GetComponent<AtmosPipeColorComponent>(PipeAt(0, 1)!.Value.Uid).Color, Is.EqualTo(Red),
                "The marker's colour wasn't applied.");

            // The pieces really link: the far ends of each run share one node group.
            Assert.That(PipeAt(0, 2)!.Value.Node.NodeGroup, Is.Not.Null);
            Assert.That(PipeAt(1, -1)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(0, 2)!.Value.Node.NodeGroup),
                "The ends of the cross aren't in one pipe net.");
            Assert.That(PipeAt(4, 0)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(3, 2)!.Value.Node.NodeGroup),
                "The ends of the bend aren't in one pipe net.");
        });
    }

    /// <summary>
    ///     Markers of another layer or colour don't connect, and a layer with an alternative prototype spawns it.
    /// </summary>
    [Test]
    public async Task NetworksStayApart()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        await Place(_red, (0, 0), (1, 0));
        await Place(_blue, (0, 1), (1, 1));
        await Place(_green, (0, -1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(E), "A red marker connected to another network.");
            Assert.That(DirectionAt(1, 0), Is.EqualTo(W), "A red marker connected to another network.");
            Assert.That(DirectionAt(0, 1), Is.EqualTo(E), "A blue marker connected to another network.");
            Assert.That(DirectionAt(1, 1), Is.EqualTo(W), "A blue marker connected to another network.");
            Assert.That(PipeAt(0, -1), Is.Null, "A lone green marker beside red ones should spawn nothing.");

            var (blueUid, blueNode) = PipeAt(0, 1)!.Value;
            Assert.That(blueNode.CurrentPipeLayer, Is.EqualTo(AtmosPipeLayer.Secondary));
            Assert.That(server.EntMan.GetComponent<MetaDataComponent>(blueUid).EntityPrototype?.ID, Is.EqualTo(HalfPipeAlt1.Id),
                "The layer's alternative prototype wasn't spawned.");
            Assert.That(server.EntMan.GetComponent<AtmosPipeColorComponent>(blueUid).Color, Is.EqualTo(Blue));
        });
    }

    /// <summary>
    ///     A terminal device faces exactly one of the pipes beside it, only that pipe points back, and terminals never
    ///     connect to each other. A device on a layer without an alternative prototype gets its layer set.
    /// </summary>
    [Test]
    public async Task TerminalConnectsToOnePipe()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        //  y=2   B
        //  y=1   B
        //  y=0   V  V
        //  y=-1  B
        //  y=-2  B
        await Place(_blueVent, (0, 0), (1, 0));
        await Place(_blue, (0, 2), (0, 1), (0, -1), (0, -2));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            var (ventUid, ventNode) = PipeAt(0, 0)!.Value;
            var ventDirection = ventNode.CurrentPipeDirection;
            Assert.That(ventDirection, Is.EqualTo(N).Or.EqualTo(S), "The vent should face one of its two pipes.");
            Assert.That(ventNode.CurrentPipeLayer, Is.EqualTo(AtmosPipeLayer.Secondary), "The vent's layer wasn't set.");
            Assert.That(server.EntMan.GetComponent<AtmosPipeColorComponent>(ventUid).Color, Is.EqualTo(Blue));

            var (chosenY, otherY) = ventDirection == N ? (1, -1) : (-1, 1);
            var backDirection = ventDirection.GetOpposite();
            Assert.That(DirectionAt(0, chosenY).HasDirection(backDirection), Is.True, "The chosen pipe doesn't point back at the vent.");
            Assert.That(DirectionAt(0, otherY).HasDirection(ventDirection), Is.False, "The pipe the vent didn't choose points at it anyway.");

            Assert.That(ventDirection.HasDirection(E), Is.False, "A vent connected to another vent.");
            Assert.That(DirectionAt(1, 0), Is.EqualTo(PipeShape.Half.ToBaseDirection()),
                "A vent with nothing to connect to should keep its default facing.");

            Assert.That(PipeAt(0, chosenY)!.Value.Node.NodeGroup, Is.SameAs(ventNode.NodeGroup), "The vent isn't in its pipe's net.");
        });
    }

    /// <summary>
    ///     Existing pipes and devices pointing at a marker are joined when their colour is compatible; ones passing
    ///     by, or of another colour, are not.
    /// </summary>
    [Test]
    public async Task JoinsPipesPointingAtIt()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        // Every straight runs north-south. Around (0, 0): a neutral one above points at it, a green one below points
        // at it, and the one beside it passes by. Above (3, 0), a red one points at it.
        await Place(StraightPipe, (0, 1), (0, -1), (1, 0), (3, 1));
        await Place(_red, (0, 0), (3, 0), (5, 0));

        // An unrotated pump's outlet faces south, at the marker below it.
        await Place(PressurePump, (5, 1));
        await server.WaitPost(() =>
        {
            ColorPipe(0, -1, Color.FromHex("#00ff00"));
            ColorPipe(3, 1, Red);
        });
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(N), "Only the neutral pipe pointing at the marker should be joined.");
            Assert.That(PipeAt(0, 1)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(0, 0)!.Value.Node.NodeGroup));
            Assert.That(DirectionAt(3, 0), Is.EqualTo(N), "A pipe of the marker's own colour pointing at it wasn't joined.");
            Assert.That(DirectionAt(5, 0), Is.EqualTo(N), "A device whose node points at the marker wasn't joined.");
        });
    }

    private void ColorPipe(int x, int y, Color color)
    {
        var server = Pair.Server;
        var uid = PipeAt(x, y)!.Value.Uid;
        server.System<AtmosPipeColorSystem>().SetColor(uid, server.EntMan.GetComponent<AtmosPipeColorComponent>(uid), color);
    }

    /// <summary>
    ///     A marker without a colour is neutral and joins markers of any colour, which still don't join each other.
    /// </summary>
    [Test]
    public async Task NeutralJoinsAnyColour()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        await Place(_red, (0, 0));
        await Place(_neutral, (1, 0));
        await Place(_green, (2, 0), (2, 1));
        await Place(_red, (1, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(1, 0), Is.EqualTo(W | E | N), "The neutral marker should join every colour around it.");
            Assert.That(DirectionAt(0, 0), Is.EqualTo(E));
            Assert.That(DirectionAt(2, 0), Is.EqualTo(W | N));
            Assert.That(DirectionAt(1, 1), Is.EqualTo(S), "A red marker joined a green one.");
            Assert.That(DirectionAt(2, 1), Is.EqualTo(S), "A green marker joined a red one.");
        });
    }

    /// <summary>
    ///     Forced directions connect whatever lies there.
    /// </summary>
    [Test]
    public async Task ForcedDirectionsAlwaysConnect()
    {
        var server = Pair.Server;
        await CreateUninitialisedMap();

        await Place(_redForcedWest, (0, 0), (3, 0));
        await Place(_red, (0, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(W | N));
            Assert.That(DirectionAt(3, 0), Is.EqualTo(W), "A lone marker with a forced direction should become a half pipe.");
        });
    }
}
