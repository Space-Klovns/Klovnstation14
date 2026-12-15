#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Piping.Shaping;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Server.Atmos.Piping.EntitySystems;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Coordinates;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Piping;

/// <summary>
///     <see cref="KsPipeShapeSpawnerSystem"/> turns a layout of markers into connected pipe pieces once the map is
///     initialised.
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
  # As the vent's, which KsPipeShapeSpawnerPrototypeTest checks of every spawner, this one included.
  - type: DeviceNetwork
    deviceNetId: AtmosDevices
    receiveFrequencyId: AtmosMonitor
    transmitFrequencyId: AtmosMonitor
    prefix: device-address-prefix-vent
  - type: KsPipeShapeSpawner
    terminal: true
    prototypes:
      Half: GasVentPump
    layer: Secondary
    color: '#0000ff'

- type: entity
  parent: KsTestPipeShapeSpawnerVentBlue
  id: KsTestPipeShapeSpawnerVentBlueForcedEast
  components:
  - type: KsPipeShapeSpawner
    forcedDirections: East

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerRedAndBlue
  components:
  - type: KsPipeShapeSpawner
    color: '#ff0000'
    additionalSets:
    - layer: Secondary
      color: '#0000ff'

- type: entity
  parent: KsTestPipeShapeSpawnerBase
  id: KsTestPipeShapeSpawnerRedAndBlueVent
  components:
  - type: DeviceNetwork
    deviceNetId: AtmosDevices
    receiveFrequencyId: AtmosMonitor
    transmitFrequencyId: AtmosMonitor
    prefix: device-address-prefix-vent
  - type: KsPipeShapeSpawner
    color: '#ff0000'
    additionalSets:
    - terminal: true
      prototypes:
        Half: GasVentPump
      layer: Secondary
      color: '#0000ff'

- type: entity
  parent: KsTestPipeShapeSpawnerVentBlue
  id: KsTestPipeShapeSpawnerVentAndScrubber
  components:
  - type: KsPipeShapeSpawner
    additionalSets:
    - terminal: true
      prototypes:
        Half: GasVentScrubber
      layer: Tertiary

- type: entity
  id: KsTestPipeShapeSpawnerDeviceList
  components:
  - type: DeviceList
  - type: DeviceNetwork

- type: entity
  parent: KsTestPipeShapeSpawnerDeviceList
  id: KsTestPipeShapeSpawnerDeviceListOfOne
  components:
  - type: DeviceList
    deviceLimit: 1

# No half duct exists, so dead ends need a stand-in.
- type: entity
  parent: MarkerBase
  id: KsTestPipeShapeSpawnerDuct
  components:
  - type: KsPipeShapeSpawner
    prototypes:
      Straight: PlumbingDuctStraight
      Bend: PlumbingDuctBend
      TJunction: PlumbingDuctTJunction
      Fourway: PlumbingDuctFourway
";

    // Not static: these only exist in the test YAML above, and the linter validates static id fields.
    private readonly EntProtoId _red = "KsTestPipeShapeSpawnerRed";
    private readonly EntProtoId _neutral = "KsTestPipeShapeSpawnerNeutral";
    private readonly EntProtoId _green = "KsTestPipeShapeSpawnerGreen";
    private readonly EntProtoId _redForcedWest = "KsTestPipeShapeSpawnerRedForcedWest";
    private readonly EntProtoId _blue = "KsTestPipeShapeSpawnerBlue";
    private readonly EntProtoId _blueVent = "KsTestPipeShapeSpawnerVentBlue";
    private readonly EntProtoId _blueVentForcedEast = "KsTestPipeShapeSpawnerVentBlueForcedEast";
    private readonly EntProtoId _duct = "KsTestPipeShapeSpawnerDuct";
    private readonly EntProtoId _redAndBlue = "KsTestPipeShapeSpawnerRedAndBlue";
    private readonly EntProtoId _redAndBlueVent = "KsTestPipeShapeSpawnerRedAndBlueVent";
    private readonly EntProtoId _ventAndScrubber = "KsTestPipeShapeSpawnerVentAndScrubber";
    private readonly EntProtoId _deviceList = "KsTestPipeShapeSpawnerDeviceList";
    private readonly EntProtoId _deviceListOfOne = "KsTestPipeShapeSpawnerDeviceListOfOne";

    private static readonly EntProtoId StraightPipe = "GasPipeStraight";
    private static readonly EntProtoId PressurePump = "GasPressurePump";
    private static readonly EntProtoId HalfPipe = "GasPipeHalf";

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
    ///     A map with a floored grid. Uninitialised, markers stay markers until <see cref="InitialiseMap"/>.
    /// </summary>
    private async Task CreateMap(bool initialised = false)
    {
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            _mapUid = mapSystem.CreateMap(out _mapId, runMapInit: initialised);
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

    private async Task<EntityUid> SpawnAt(EntProtoId prototype, int x, int y)
    {
        var server = Pair.Server;
        var uid = EntityUid.Invalid;
        await server.WaitPost(() => uid = server.EntMan.SpawnAttachedTo(prototype, _grid.Owner.ToCoordinates(x + 0.5f, y + 0.5f)));
        return uid;
    }

    private async Task InitialiseMap()
    {
        var server = Pair.Server;
        await server.WaitPost(() => server.System<SharedMapSystem>().InitializeMap(_mapId));
        await Resolve();
    }

    /// <summary>
    ///     Runs ticks for the markers to resolve, deletions to drain and node groups to form.
    /// </summary>
    private async Task Resolve()
    {
        var server = Pair.Server;
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var query = server.EntMan.AllEntityQueryEnumerator<KsPipeShapeSpawnerComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                Assert.That(transformComponent.MapUid, Is.Not.EqualTo(_mapUid), $"Marker {server.EntMan.ToPrettyString(uid)} survived map init.");
            }
        });
    }

    /// <summary>
    ///     The anchored pipe node on a tile, on <paramref name="layer"/> if given, or null when there is none. Must be
    ///     called on the game thread.
    /// </summary>
    private (EntityUid Uid, Node Node)? PipeAt(int x, int y, AtmosPipeLayer? layer = null)
    {
        var server = Pair.Server;
        var found = new List<(EntityUid, Node)>();
        var enumerator = server.System<SharedMapSystem>().GetAnchoredEntities(_grid, new Vector2i(x, y));
        while (enumerator.MoveNext(out var uid))
        {
            if (!server.EntMan.TryGetComponent(uid, out NodeContainerComponent? nodeContainer))
                continue;

            found.AddRange(nodeContainer.Nodes.Values
                .Where(node => node is IPipeNode pipeNode && (layer == null || pipeNode.Layer == layer))
                .Select(node => (uid.Value, node)));
        }

        Assert.That(found, Has.Count.LessThanOrEqualTo(1), $"More than one pipe node at ({x}, {y}).");
        return found.Count == 0 ? null : found[0];
    }

    /// <summary>
    ///     The directions a node links in, as the node itself tracks them.
    /// </summary>
    private static PipeDirection CurrentDirection(Node node)
    {
        return node switch
        {
            PipeNode pipeNode => pipeNode.CurrentPipeDirection,
            PlumbingNode plumbingNode => plumbingNode.CurrentPipeDirection,
            _ => throw new AssertionException($"Unexpected node type {node.GetType()}."),
        };
    }

    private PipeDirection DirectionAt(int x, int y, AtmosPipeLayer? layer = null)
    {
        var pipe = PipeAt(x, y, layer);
        Assert.That(pipe, Is.Not.Null, $"Nothing was spawned at ({x}, {y}).");
        return CurrentDirection(pipe!.Value.Node);
    }

    /// <summary>
    ///     Halves, straights, bends, T-junctions and a fourway, each rotated to its neighbours, forming one network.
    /// </summary>
    [Test]
    public async Task ShapesFollowNeighbours()
    {
        var server = Pair.Server;
        await CreateMap();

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
        await CreateMap();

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
            Assert.That(((IPipeNode)blueNode).Layer, Is.EqualTo(AtmosPipeLayer.Secondary));
            server.ProtoMan.Index(HalfPipe).TryComp<AtmosPipeLayersComponent>(out var halfPipeLayers, server.EntMan.ComponentFactory);
            Assert.That(server.System<AtmosPipeLayersSystem>().TryGetAlternativePrototype(halfPipeLayers!, AtmosPipeLayer.Secondary, out var halfPipeAlternative));
            Assert.That(server.EntMan.GetComponent<MetaDataComponent>(blueUid).EntityPrototype?.ID, Is.EqualTo(halfPipeAlternative.Id),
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
        await CreateMap();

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
            var ventDirection = CurrentDirection(ventNode);
            Assert.That(ventDirection, Is.EqualTo(N).Or.EqualTo(S), "The vent should face one of its two pipes.");
            Assert.That(((IPipeNode)ventNode).Layer, Is.EqualTo(AtmosPipeLayer.Secondary), "The vent's layer wasn't set.");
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
        await CreateMap();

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
        await CreateMap();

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
        await CreateMap();

        await Place(_redForcedWest, (0, 0), (3, 0));
        await Place(_red, (0, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(W | N));
            Assert.That(DirectionAt(3, 0), Is.EqualTo(W), "A lone marker with a forced direction should become a half pipe.");
        });
    }

    /// <summary>
    ///     A device that takes its layer after spawning (no alternative prototype) anchors on that layer, so a pipe of
    ///     another layer on its tile doesn't knock it loose.
    /// </summary>
    [Test]
    public async Task LayeredDeviceSharesItsTileWithAnotherLayer()
    {
        var server = Pair.Server;
        await CreateMap();

        // The primary straight runs north-south through the vent's tile, overlapping the vent's north on its own layer.
        await Place(StraightPipe, (0, 0));
        await Place(_blueVent, (0, 0));
        await Place(_blue, (0, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(PipeAt(0, 0, AtmosPipeLayer.Secondary), Is.Not.Null, "The vent was knocked loose by the primary pipe on its tile.");
            Assert.That(DirectionAt(0, 0, AtmosPipeLayer.Secondary), Is.EqualTo(N));
            Assert.That(PipeAt(0, 1)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(0, 0, AtmosPipeLayer.Secondary)!.Value.Node.NodeGroup));
        });
    }

    /// <summary>
    ///     A terminal with a forced direction takes it over a pipe that would otherwise be chosen.
    /// </summary>
    [Test]
    public async Task TerminalTakesItsForcedDirection()
    {
        var server = Pair.Server;
        await CreateMap();

        await Place(_blueVentForcedEast, (0, 0));
        await Place(_blue, (0, 1), (1, 0));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(E), "The vent didn't take its forced direction.");
            Assert.That(DirectionAt(1, 0), Is.EqualTo(W));
            Assert.That(PipeAt(0, 1), Is.Null, "The pipe the vent didn't face should have had nothing to connect to.");
        });
    }

    /// <summary>
    ///     Two markers of one network stacked on a tile make one piece, not a second one knocked loose.
    /// </summary>
    [Test]
    public async Task StackedMarkersMakeOnePiece()
    {
        var server = Pair.Server;
        await CreateMap();

        await Place(_red, (0, 0), (0, 0), (0, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(N));
            Assert.That(DirectionAt(0, 1), Is.EqualTo(S));

            var pieces = 0;
            var query = server.EntMan.AllEntityQueryEnumerator<NodeContainerComponent, TransformComponent>();
            while (query.MoveNext(out _, out var transformComponent))
            {
                if (transformComponent.MapUid == _mapUid)
                    pieces++;
            }

            Assert.That(pieces, Is.EqualTo(2), "The stacked markers spawned more than one piece.");
        });
    }

    /// <summary>
    ///     Markers spawned one after another on a live map resolve together, rather than each seeing only those
    ///     spawned before it.
    /// </summary>
    [Test]
    public async Task ResolvesOnAnInitialisedMap()
    {
        var server = Pair.Server;
        await CreateMap(initialised: true);

        await Place(_red, (0, 0), (1, 0), (1, 1));
        await Resolve();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(E));
            Assert.That(DirectionAt(1, 0), Is.EqualTo(W | N));
            Assert.That(DirectionAt(1, 1), Is.EqualTo(S));
        });
    }

    /// <summary>
    ///     A spawner with several sets spawns a piece on each set's layer, each shaped by its own network alone.
    /// </summary>
    [Test]
    public async Task EverySetShapesToItsOwnNetwork()
    {
        var server = Pair.Server;
        await CreateMap();

        //  y=1   R  .
        //  y=0   RB RB
        //  y=-1  .  B
        await Place(_redAndBlue, (0, 0), (1, 0));
        await Place(_red, (0, 1));
        await Place(_blue, (1, -1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0, AtmosPipeLayer.Primary), Is.EqualTo(E | N), "The first set didn't shape to the red network.");
            Assert.That(DirectionAt(1, 0, AtmosPipeLayer.Primary), Is.EqualTo(W), "The first set joined the blue marker.");
            Assert.That(DirectionAt(0, 0, AtmosPipeLayer.Secondary), Is.EqualTo(E), "The additional set joined the red marker.");
            Assert.That(DirectionAt(1, 0, AtmosPipeLayer.Secondary), Is.EqualTo(W | S), "The additional set didn't shape to the blue network.");

            var blueUid = PipeAt(1, 0, AtmosPipeLayer.Secondary)!.Value.Uid;
            Assert.That(server.EntMan.GetComponent<AtmosPipeColorComponent>(blueUid).Color, Is.EqualTo(Blue), "The additional set's colour wasn't applied.");
            Assert.That(PipeAt(1, -1)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(0, 0, AtmosPipeLayer.Secondary)!.Value.Node.NodeGroup),
                "The blue run isn't one pipe net.");
        });
    }

    /// <summary>
    ///     An additional set can list its own shape prototypes and be a terminal, which pipe markers point back at.
    /// </summary>
    [Test]
    public async Task AdditionalSetCanBeATerminal()
    {
        var server = Pair.Server;
        await CreateMap();

        //  y=1   B
        //  y=0   RV R
        await Place(_redAndBlueVent, (0, 0));
        await Place(_red, (1, 0));
        await Place(_blue, (0, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0, AtmosPipeLayer.Primary), Is.EqualTo(E));
            var (ventUid, ventNode) = PipeAt(0, 0, AtmosPipeLayer.Secondary)!.Value;
            Assert.That(server.EntMan.HasComponent<GasVentPumpComponent>(ventUid), "The additional set's own shape prototype wasn't spawned.");
            Assert.That(CurrentDirection(ventNode), Is.EqualTo(N), "The vent didn't face the blue marker.");
            Assert.That(DirectionAt(0, 1), Is.EqualTo(S), "The blue marker didn't point back at the vent.");
        });
    }

    /// <summary>
    ///     The devices a spawner becomes take its place on the device lists it was put on, both of them when it becomes
    ///     two, and the lists and devices agree on it.
    /// </summary>
    [Test]
    public async Task SpawnedDevicesTakeTheSpawnersPlaceOnDeviceLists()
    {
        var server = Pair.Server;
        await CreateMap();

        var listUid = await SpawnAt(_deviceList, 4, 4);
        var ventSpawnerUid = await SpawnAt(_blueVent, 0, 0);
        var pairSpawnerUid = await SpawnAt(_ventAndScrubber, 2, 0);
        await Place(_blue, (0, 1));
        await server.WaitPost(() => server.System<DeviceListSystem>().UpdateDeviceList(listUid, [ventSpawnerUid, pairSpawnerUid]));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            var devices = server.EntMan.GetComponent<DeviceListComponent>(listUid).Devices;
            var expected = new[]
            {
                PipeAt(0, 0, AtmosPipeLayer.Secondary)!.Value.Uid,
                PipeAt(2, 0, AtmosPipeLayer.Secondary)!.Value.Uid,
                PipeAt(2, 0, AtmosPipeLayer.Tertiary)!.Value.Uid,
            };
            Assert.That(devices, Is.EquivalentTo(expected), "The list doesn't hold exactly the devices the spawners became.");

            foreach (var deviceUid in expected)
            {
                Assert.That(server.EntMan.GetComponent<DeviceNetworkComponent>(deviceUid).DeviceLists, Does.Contain(listUid),
                    $"{server.EntMan.ToPrettyString(deviceUid)} doesn't know it is on the list.");
            }
        });
    }

    /// <summary>
    ///     The device takes the spawner's own place, so a list with no room to spare still gets it.
    /// </summary>
    [Test]
    public async Task ADeviceFitsOnAFullList()
    {
        var server = Pair.Server;
        await CreateMap();

        var listUid = await SpawnAt(_deviceListOfOne, 4, 4);
        var ventSpawnerUid = await SpawnAt(_blueVent, 0, 0);
        await Place(_blue, (0, 1));
        await server.WaitPost(() => server.System<DeviceListSystem>().UpdateDeviceList(listUid, [ventSpawnerUid]));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<DeviceListComponent>(listUid).Devices, Is.EquivalentTo(new[] { PipeAt(0, 0)!.Value.Uid }),
                "A full list didn't get the vent in its spawner's place.");
        });
    }

    /// <summary>
    ///     A spawner's place on a device list is saved with the map, so a saved map still links the devices it
    ///     becomes when loaded and initialised.
    /// </summary>
    [Test]
    public async Task DeviceListLinksSurviveAMapSave()
    {
        var server = Pair.Server;
        await CreateMap();

        var listUid = await SpawnAt(_deviceList, 4, 4);
        var ventSpawnerUid = await SpawnAt(_blueVent, 0, 0);
        await Place(_blue, (0, 1));
        await server.WaitPost(() => server.System<DeviceListSystem>().UpdateDeviceList(listUid, [ventSpawnerUid]));

        await server.WaitPost(() =>
        {
            var mapLoader = server.System<MapLoaderSystem>();
            var writer = new StringWriter();
            Assert.That(mapLoader.TrySaveMap(_mapUid, writer), "The map didn't save.");
            server.EntMan.DeleteEntity(_mapUid);

            Assert.That(mapLoader.TryLoadMap(new StringReader(writer.ToString()), "pipe shape spawner device lists", out var map, out var grids),
                "The map didn't load.");
            _mapUid = map!.Value.Owner;
            _mapId = map.Value.Comp.MapId;
            _grid = grids!.Single();

            listUid = EntityUid.Invalid;
            var query = server.EntMan.AllEntityQueryEnumerator<DeviceListComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == _mapUid)
                    listUid = uid;
            }

            Assert.That(listUid, Is.Not.EqualTo(EntityUid.Invalid), "The device list wasn't saved.");
            var devices = server.EntMan.GetComponent<DeviceListComponent>(listUid).Devices;
            Assert.That(devices.Count, Is.EqualTo(1));
            Assert.That(server.EntMan.HasComponent<KsPipeShapeSpawnerComponent>(devices.Single()), "The list lost its spawner in the save.");
        });
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.GetComponent<DeviceListComponent>(listUid).Devices, Is.EquivalentTo(new[] { PipeAt(0, 0)!.Value.Uid }),
                "The loaded map's list doesn't hold the vent its spawner became.");
        });
    }

    /// <summary>
    ///     Plumbing ducts work from YAML alone; with no half duct, a dead end gets a straight.
    /// </summary>
    [Test]
    public async Task PlumbingDuctsShapeToo()
    {
        var server = Pair.Server;
        await CreateMap();

        await Place(_duct, (0, 0), (1, 0), (1, 1));
        await InitialiseMap();

        await server.WaitAssertion(() =>
        {
            Assert.That(DirectionAt(0, 0), Is.EqualTo(W | E), "A dead-end duct should be a straight.");
            Assert.That(DirectionAt(1, 0), Is.EqualTo(W | N));
            Assert.That(DirectionAt(1, 1), Is.EqualTo(N | S), "A dead-end duct should be a straight.");
            Assert.That(PipeAt(0, 0)!.Value.Node.NodeGroup, Is.Not.Null);
            Assert.That(PipeAt(1, 1)!.Value.Node.NodeGroup, Is.SameAs(PipeAt(0, 0)!.Value.Node.NodeGroup),
                "The ducts aren't in one network.");
        });
    }
}
