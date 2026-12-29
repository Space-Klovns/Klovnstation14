#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Starlight.Plumbing.Components;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared._KS14.Plumbing.LiquidPump;
using Content.Shared._Starlight.Plumbing;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Construction.Components;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.NodeContainer;
using Content.Shared.Prototypes;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     The liquid pump only goes on a source's tile, binds to that source while anchored, and moves the
///         source's solution into its buffer and on into the plumbing network.
/// </summary>
[TestFixture]
public sealed class KsLiquidPumpTests : InteractionTest
{
    private static readonly EntProtoId RpldPrototype = "RPLD";
    private static readonly EntProtoId LiquidPumpPrototype = "KsLiquidPump";
    private static readonly EntProtoId GeyserBasePrototype = "KsGeyserBase";
    private static readonly EntProtoId TankPrototype = "PlumbingTank";
    private static readonly EntProtoId DuctPrototype = "PlumbingDuctStraight";
    private static readonly EntProtoId WrenchPrototype = "Wrench";
    private static readonly ProtoId<RCDPrototype> LiquidPumpRecipe = "KsPlumbingLiquidPump";
    private static readonly ProtoId<ReagentPrototype> BloodReagent = "Blood";

    private readonly EntProtoId _testGeyser = "KsTestLiquidPumpGeyser";

    [TestPrototypes]
    private const string LiquidPumpTestPrototypes = @"
- type: entity
  id: KsTestLiquidPumpGeyser
  parent: KsGeyserBase
  components:
  - type: Solution
    id: solution
    solution:
      maxVol: 1500
      reagents:
      - ReagentId: Water
        Quantity: 100
      temperature: 350
";

    private async Task<NetEntity> PutLiquidPumpRecipeInHands()
    {
        var rpld = await PlaceInHands(RpldPrototype);
        var rpldUid = ToServer(rpld);
        await Server.WaitPost(() =>
        {
            var component = SEntMan.GetComponent<RCDComponent>(rpldUid);
            var recipe = component.AvailablePrototypes.Single(id => ProtoMan.Index(id).Prototype == LiquidPumpPrototype.Id);
            SEntMan.EventBus.RaiseLocalEvent(rpldUid, new RCDSystemMessage(recipe));
        });
        await RunTicks(5);
        return rpld;
    }

    private bool ServerSaysValid(NetEntity rpld, EntityCoordinates coordinates)
    {
        var rpldUid = ToServer(rpld);
        var component = SEntMan.GetComponent<RCDComponent>(rpldUid);
        var grid = MapData.Grid;
        var tile = MapSystem.GetTileRef(grid, coordinates);
        return SEntMan.System<RCDSystem>().IsRCDOperationStillValid(rpldUid, component, grid.Owner, grid.Comp,
            tile, tile.GridIndices, null, SPlayer, popMsgs: false);
    }

    private async Task<bool> ClientSaysValid(NetEntity rpld, EntityCoordinates coordinates)
    {
        var valid = false;
        await Client.WaitPost(() =>
        {
            var clientRcdUid = CEntMan.GetEntity(rpld);
            var clientPlayerUid = CEntMan.GetEntity(Player);
            var clientGridUid = CEntMan.GetEntity(SEntMan.GetNetEntity(MapData.Grid.Owner));
            var mapGrid = CEntMan.GetComponent<MapGridComponent>(clientGridUid);
            var component = CEntMan.GetComponent<RCDComponent>(clientRcdUid);
            var mapSystem = CEntMan.System<SharedMapSystem>();
            var clientCoords = CEntMan.GetCoordinates(SEntMan.GetNetCoordinates(coordinates));
            var tile = mapSystem.GetTileRef(clientGridUid, mapGrid, clientCoords);
            valid = CEntMan.System<RCDSystem>().IsRCDOperationStillValid(clientRcdUid, component, clientGridUid,
                mapGrid, tile, tile.GridIndices, null, clientPlayerUid, popMsgs: false);
        });
        return valid;
    }

    [Test]
    public async Task PlacingPumpOnGeyserIsValidAndElsewhereIsNot()
    {
        var geyserCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        var plainCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, -1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(geyserCoords), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(plainCoords), MapData.Grid);

        EntityUid geyserUid = default;
        await Server.WaitPost(() => geyserUid = SEntMan.SpawnEntity(_testGeyser, geyserCoords));
        await RunTicks(5);

        var rpld = await PutLiquidPumpRecipeInHands();
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(geyserUid).EntityPrototype?.ID, Is.EqualTo(_testGeyser.Id));
            Assert.That(ServerSaysValid(rpld, geyserCoords), Is.True, "A pump should be placeable on a geyser's tile.");
            Assert.That(ServerSaysValid(rpld, plainCoords), Is.False, "A pump should not be placeable off a geyser.");
        });

        Assert.That(await ClientSaysValid(rpld, geyserCoords), Is.True, "The client should predict the geyser tile as valid.");
        Assert.That(await ClientSaysValid(rpld, plainCoords), Is.False, "The client should predict a plain tile as invalid.");

        await Server.WaitPost(() => SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords));
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSaysValid(rpld, geyserCoords), Is.False, "A geyser should not take a second pump.");
        });
        Assert.That(await ClientSaysValid(rpld, geyserCoords), Is.False, "The client should reject a second pump on a geyser.");
    }

    [Test]
    public async Task PumpCanOnlyAnchorOnGeyser()
    {
        var geyserCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        var plainCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, -1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(geyserCoords), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(plainCoords), MapData.Grid);

        EntityUid geyserUid = default;
        EntityUid pumpUid = default;
        EntityUid wrenchUid = default;
        await Server.WaitPost(() =>
        {
            geyserUid = SEntMan.SpawnEntity(_testGeyser, geyserCoords);
            pumpUid = SEntMan.SpawnEntity(LiquidPumpPrototype, plainCoords);
            wrenchUid = SEntMan.SpawnEntity(WrenchPrototype, plainCoords);
            Transform.Unanchor(pumpUid);
        });
        await RunTicks(3);

        await Server.WaitPost(() =>
        {
            SEntMan.System<AnchorableSystem>().TryToggleAnchor(pumpUid, SPlayer, wrenchUid);
        });
        await RunTicks(1);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.False, "A pump off a geyser tile must not anchor.");
            Assert.That(xform.ParentUid, Is.Not.EqualTo(geyserUid));
        });

        await Server.WaitPost(() =>
        {
            Transform.SetCoordinates(pumpUid, geyserCoords);
        });
        await RunTicks(2);

        await Server.WaitPost(() =>
        {
            SEntMan.System<AnchorableSystem>().TryToggleAnchor(pumpUid, SPlayer, wrenchUid);
        });
        await RunTicks(1);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            var pump = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.True, "A pump on a geyser tile should anchor.");
            Assert.That(pump.SourceUid, Is.EqualTo(geyserUid), "An anchored pump should bind to the geyser.");
            Assert.That(xform.ParentUid, Is.EqualTo(MapData.Grid.Owner), "The anchored pump must stay parented to the grid.");
        });
    }

    [Test]
    public async Task SecondPumpCannotAnchorOnGeyser()
    {
        var geyserCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(geyserCoords), MapData.Grid);

        EntityUid secondPump = default;
        EntityUid wrenchUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(_testGeyser, geyserCoords);
            SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords);
            secondPump = SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords);
            Transform.Unanchor(secondPump);
            wrenchUid = SEntMan.SpawnEntity(WrenchPrototype, geyserCoords);
        });
        await RunTicks(3);

        await Server.WaitPost(() =>
        {
            SEntMan.System<AnchorableSystem>().TryToggleAnchor(secondPump, SPlayer, wrenchUid);
        });
        await RunTicks(1);
        await AwaitDoAfters();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(secondPump).Anchored, Is.False, "A geyser should not take a second liquid pump.");
        });
    }

    [Test]
    public async Task PumpFeedsADuctOnEverySide()
    {
        var geyserTile = MapData.Tile.GridIndices + Vector2i.Down * 2;
        EntityUid pumpUid = default;
        var ducts = new Dictionary<Direction, EntityUid>();
        await Server.WaitPost(() =>
        {
            EntityCoordinates At(Vector2i tile)
            {
                MapSystem.SetTile(MapData.Grid, tile, MapData.Tile.Tile);
                return MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, tile);
            }

            var geyserCoords = At(geyserTile);
            SEntMan.SpawnEntity(_testGeyser, geyserCoords);
            pumpUid = SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords);

            // A straight duct drawn north to south, turned to point at the pump.
            foreach (var side in new[] { Direction.North, Direction.South, Direction.East, Direction.West })
                ducts[side] = SEntMan.SpawnAttachedTo(DuctPrototype, At(geyserTile + side.ToIntVec()), rotation: side.ToAngle());
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            PlumbingNode NodeOf(EntityUid uid) => SEntMan.GetComponent<NodeContainerComponent>(uid).Nodes.Values.OfType<PlumbingNode>().Single();

            var pumpNetwork = NodeOf(pumpUid).NodeGroup;
            Assert.That(pumpNetwork, Is.Not.Null, "The pump's outlet is in no plumbing network.");
            using (Assert.EnterMultipleScope())
            {
                foreach (var (side, ductUid) in ducts)
                    Assert.That(NodeOf(ductUid).NodeGroup, Is.SameAs(pumpNetwork), $"The pump doesn't feed a duct to its {side}.");
            }
        });
    }

    [Test]
    public async Task PumpBindsToSourceAndDetaches()
    {
        var geyserCoords = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(geyserCoords), MapData.Grid);

        EntityUid geyserUid = default;
        EntityUid pumpUid = default;
        Vector2 initialWorldPosition = default;
        await Server.WaitPost(() =>
        {
            geyserUid = SEntMan.SpawnEntity(_testGeyser, geyserCoords);
            pumpUid = SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords);
        });
        await RunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            var pump = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.True);
            Assert.That(pump.SourceUid, Is.EqualTo(geyserUid), "A pump spawned anchored on a geyser should bind to it.");
            Assert.That(xform.ParentUid, Is.EqualTo(MapData.Grid.Owner), "An anchored pump must stay parented to the grid.");
            Assert.That((Transform.GetWorldPosition(xform) - Transform.GetWorldPosition(geyserUid)).Length(), Is.LessThan(0.01f));

            var grid = MapData.Grid;
            var tile = MapSystem.TileIndicesFor(grid, xform.Coordinates);
            var anchored = MapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, tile);
            var found = false;
            while (anchored.MoveNext(out var anchoredUid))
            {
                if (anchoredUid == pumpUid)
                    found = true;
            }
            Assert.That(found, Is.True, "The bound pump should keep its snapgrid membership.");
            initialWorldPosition = Transform.GetWorldPosition(xform);
            SEntMan.System<SharedAppearanceSystem>().SetData(pumpUid, PlumbingVisuals.Running, true);
        });

        await Server.WaitPost(() =>
        {
            Transform.Unanchor(pumpUid);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            var pump = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.False);
            Assert.That(pump.SourceUid, Is.Null, "Unanchoring should detach the pump from its geyser.");
            Assert.That(xform.ParentUid, Is.EqualTo(MapData.Grid.Owner), "Unanchoring should leave the pump on the grid.");
            Assert.That((Transform.GetWorldPosition(xform) - initialWorldPosition).Length(), Is.LessThan(0.01f),
                "Detaching should preserve the pump's world position.");
            Assert.That(SEntMan.System<SharedAppearanceSystem>().TryGetData<bool>(pumpUid, PlumbingVisuals.Running, out var running) && !running,
                Is.True, "Unanchoring should stop the pump visual.");
        });

        await Server.WaitPost(() =>
        {
            Transform.AnchorEntity(pumpUid);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            var pump = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.True);
            Assert.That(pump.SourceUid, Is.EqualTo(geyserUid), "Re-anchoring on the geyser should bind the pump again.");
            Assert.That(xform.ParentUid, Is.EqualTo(MapData.Grid.Owner));
        });

        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(geyserUid);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(pumpUid), Is.True, "Deleting the geyser should leave the pump behind.");
            var xform = SEntMan.GetComponent<TransformComponent>(pumpUid);
            var pump = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            Assert.That(xform.Anchored, Is.False, "A pump whose geyser is deleted should be unanchored.");
            Assert.That(pump.SourceUid, Is.Null, "A pump whose geyser is deleted should be detached from it.");
            Assert.That(xform.ParentUid, Is.EqualTo(MapData.Grid.Owner), "A pump whose geyser is deleted should stay on the grid.");
            Assert.That((Transform.GetWorldPosition(xform) - initialWorldPosition).Length(), Is.LessThan(0.01f),
                "Detaching on geyser deletion should preserve the pump's world position.");
        });
    }

    [Test]
    public async Task PumpMovesGeyserIntoTheNetworkWithCapAndRate()
    {
        var geyserTile = MapData.Tile.GridIndices + Vector2i.Down;
        var tankTile = geyserTile + Vector2i.Down;
        var geyserCoords = MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, geyserTile);
        var tankCoords = MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, tankTile);

        EntityUid geyserUid = default;
        EntityUid pumpUid = default;
        EntityUid tankUid = default;
        await Server.WaitPost(() =>
        {
            MapSystem.SetTile(MapData.Grid, geyserTile, MapData.Tile.Tile);
            MapSystem.SetTile(MapData.Grid, tankTile, MapData.Tile.Tile);
            geyserUid = SEntMan.SpawnEntity(_testGeyser, geyserCoords);
            pumpUid = SEntMan.SpawnEntity(LiquidPumpPrototype, geyserCoords);
            tankUid = SEntMan.SpawnEntity(TankPrototype, tankCoords);
        });
        await RunTicks(3);

        var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
        var appearanceSystem = SEntMan.System<SharedAppearanceSystem>();
        var pumpComponent = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
        var deviceComponent = SEntMan.GetComponent<PlumbingDeviceComponent>(pumpUid);
        Assert.That(solutionSystem.TryGetSolution(pumpUid, pumpComponent.BufferSolutionName, out var bufferEntity, out var buffer));
        Assert.That(solutionSystem.TryGetSolution(geyserUid, SEntMan.GetComponent<KsLiquidPumpSourceComponent>(geyserUid).SolutionName,
            out var geyserSolutionEntity, out var geyserSolution));
        Assert.That(solutionSystem.TryGetSolution(tankUid, "tank", out var tankSolutionEntity, out var tankSolution));

        var bufferEnt = bufferEntity!.Value;
        var geyserSolutionEnt = geyserSolutionEntity!.Value;
        var tankSolutionEnt = tankSolutionEntity!.Value;
        var bufferSolution = buffer!;
        var geyserSol = geyserSolution!;
        var tankSol = tankSolution!;

        var transferRate = pumpComponent.TransferRate;
        var intervalSeconds = (float) deviceComponent.UpdateInterval.TotalSeconds;
        var bufferCapacity = bufferSolution.MaxVolume;
        var blood = new ReagentId(BloodReagent, new List<ReagentData> { new DnaData { DNA = "GATTACA" } });
        const float geyserTemperature = 350f;

        await Server.WaitPost(() =>
        {
            solutionSystem.RemoveAllSolution(geyserSolutionEnt);
            geyserSol.AddReagent(blood, bufferCapacity * 2);
            geyserSol.Temperature = geyserTemperature;
            solutionSystem.RemoveAllSolution(bufferEnt);
        });

        // A quarter interval moves a quarter of the per-second rate, so the rate itself is exercised.
        var partialDt = intervalSeconds / 4f;
        var expectedPartial = FixedPoint2.New((float) transferRate * partialDt);
        await Server.WaitPost(() =>
        {
            var ev = new PlumbingDeviceUpdateEvent(partialDt);
            SEntMan.EventBus.RaiseLocalEvent(pumpUid, ref ev);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(bufferSolution.Volume, Is.EqualTo(expectedPartial), "The pump should move TransferRate * dt.");
            Assert.That(geyserSol.Volume, Is.EqualTo(bufferCapacity * 2 - expectedPartial));
            Assert.That(appearanceSystem.TryGetData<bool>(pumpUid, PlumbingVisuals.Running, out var running) && running,
                Is.True, "Moving reagent should run the pump.");
        });

        // A full interval cannot overfill the buffer: it stops at maxVol.
        var beforeFull = bufferSolution.Volume;
        var availableBeforeFull = bufferSolution.AvailableVolume;
        await Server.WaitPost(() =>
        {
            var ev = new PlumbingDeviceUpdateEvent(intervalSeconds);
            SEntMan.EventBus.RaiseLocalEvent(pumpUid, ref ev);
        });

        await Server.WaitAssertion(() =>
        {
            var moved = bufferSolution.Volume - beforeFull;
            Assert.That(bufferSolution.Volume, Is.EqualTo(bufferCapacity), "The pump should fill its buffer to maxVol and no further.");
            Assert.That(moved, Is.LessThanOrEqualTo(FixedPoint2.Min(FixedPoint2.New((float) transferRate * intervalSeconds), availableBeforeFull) + FixedPoint2.New(0.01)));
            Assert.That(geyserSol.Volume, Is.EqualTo(bufferCapacity), "Only the buffer capacity should have left the geyser.");
            Assert.That(appearanceSystem.TryGetData<bool>(pumpUid, PlumbingVisuals.Running, out var running) && running,
                Is.True, "The pump that moved the last reagent should still run on that update.");
        });

        // Full buffer: nothing moves and the pump stops.
        var volumeWhenFull = bufferSolution.Volume;
        await Server.WaitPost(() =>
        {
            var ev = new PlumbingDeviceUpdateEvent(intervalSeconds);
            SEntMan.EventBus.RaiseLocalEvent(pumpUid, ref ev);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(bufferSolution.Volume, Is.EqualTo(volumeWhenFull), "A full buffer must not overflow.");
            Assert.That(appearanceSystem.TryGetData<bool>(pumpUid, PlumbingVisuals.Running, out var running) && !running,
                Is.True, "A full buffer should stop the pump.");
        });

        // Empty geyser: nothing moves and the pump stays stopped.
        await Server.WaitPost(() =>
        {
            solutionSystem.RemoveAllSolution(bufferEnt);
            solutionSystem.RemoveAllSolution(geyserSolutionEnt);
            var ev = new PlumbingDeviceUpdateEvent(intervalSeconds);
            SEntMan.EventBus.RaiseLocalEvent(pumpUid, ref ev);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(bufferSolution.Volume, Is.EqualTo(FixedPoint2.Zero), "An empty geyser must not move reagent.");
            Assert.That(appearanceSystem.TryGetData<bool>(pumpUid, PlumbingVisuals.Running, out var running) && !running,
                Is.True, "An empty geyser should stop the pump.");
        });

        // Downstream: the buffer outlet feeds a tank on the duct with temperature and reagent data intact.
        var downstreamVolume = FixedPoint2.New(80);
        await Server.WaitPost(() =>
        {
            solutionSystem.RemoveAllSolution(bufferEnt);
            solutionSystem.RemoveAllSolution(tankSolutionEnt);
            solutionSystem.RemoveAllSolution(geyserSolutionEnt);
            geyserSol.AddReagent(blood, downstreamVolume);
            geyserSol.Temperature = geyserTemperature;
        });

        var tickRate = (int) Server.ResolveDependency<IGameTiming>().TickRate;
        var received = false;
        var maxSeconds = 30f;
        for (var elapsed = 0f; elapsed < maxSeconds && !received; elapsed += 0.5f)
        {
            await Server.WaitRunTicks(Math.Max(1, tickRate / 2));
            await Server.WaitAssertion(() =>
            {
                received = tankSol.GetTotalPrototypeQuantity(BloodReagent) > FixedPoint2.Zero;
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(received, Is.True, "The liquid pump's buffer never reached the downstream tank.");
            var receivedBlood = tankSol.GetReagentQuantity(blood);
            Assert.That(receivedBlood, Is.GreaterThan(FixedPoint2.Zero), "The downstream tank lost the blood's reagent data.");
            Assert.That(tankSol.Temperature, Is.EqualTo(geyserTemperature).Within(0.5f),
                "The geyser's temperature should survive into the downstream tank.");
            Assert.That(tankSol.Volume, Is.LessThanOrEqualTo(downstreamVolume));
        });
    }

    private async Task<Vector2> ClientLayerOffset(EntityUid serverUid)
    {
        var clientUid = ToClient(SEntMan.GetNetEntity(serverUid));
        var offset = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientUid);
            var spriteEnt = new Entity<SpriteComponent?>(clientUid, sprite);
            var layerIndex = spriteSystem.LayerMapGet(spriteEnt, PlumbingVisualLayers.Base);
            Assert.That(spriteSystem.TryGetLayer(spriteEnt, layerIndex, out var layer, false), Is.True);
            offset = layer!.Offset;
        });
        return offset;
    }

    [Test]
    public async Task PumpSpriteOffsetsUpOnlyWhileAnchoredOnGeyser()
    {
        Assert.That(ProtoMan.TryGetVariantCollection<EntityPrototype>(ProtoMan.Index(LiquidPumpPrototype), out var variants),
            $"{LiquidPumpPrototype} has no layer variants.");
        var baseTile = MapData.Tile.GridIndices;
        var entities = new List<(EntityUid Geyser, EntityUid Pump, EntityUid PlainPump)>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < variants!.Count; i++)
            {
                var geyserTile = baseTile + new Vector2i(0, -(i + 1));
                var plainTile = geyserTile + new Vector2i(1, 0);
                MapSystem.SetTile(MapData.Grid, geyserTile, MapData.Tile.Tile);
                MapSystem.SetTile(MapData.Grid, plainTile, MapData.Tile.Tile);
            }
        });
        await RunTicks(1);
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < variants!.Count; i++)
            {
                var geyserTile = baseTile + new Vector2i(0, -(i + 1));
                var plainTile = geyserTile + new Vector2i(1, 0);
                var geyserCoords = MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, geyserTile);
                var plainCoords = MapSystem.GridTileToLocal(MapData.Grid, MapData.Grid.Comp, plainTile);
                var variant = new EntProtoId(variants[i].Id);
                var geyserUid = SEntMan.SpawnEntity(_testGeyser, geyserCoords);
                var pumpUid = SEntMan.SpawnEntity(variant, geyserCoords);
                var plainPumpUid = SEntMan.SpawnEntity(variant, plainCoords);
                entities.Add((geyserUid, pumpUid, plainPumpUid));
            }
        });
        await RunTicks(5);

        foreach (var (geyserUid, pumpUid, plainPumpUid) in entities)
        {
            var pumpComponent = SEntMan.GetComponent<KsLiquidPumpComponent>(pumpUid);
            var plainComponent = SEntMan.GetComponent<KsLiquidPumpComponent>(plainPumpUid);
            Assert.That(pumpComponent.SourceOffset, Is.EqualTo(Vector2.Zero),
                "The liquid pump should have no offset by default when on its source.");
            var expectedAnchored = pumpComponent.LayerOffset + pumpComponent.SourceOffset;
            var expectedPlain = pumpComponent.LayerOffset;

            Assert.That(pumpComponent.SourceUid, Is.EqualTo(geyserUid), "A pump anchored on a geyser should bind to it.");
            Assert.That(plainComponent.SourceUid, Is.Null);
            Assert.That((await ClientLayerOffset(pumpUid) - expectedAnchored).Length(), Is.LessThan(0.0001f),
                "An anchored pump on a source should use its layer offset plus optional source offset.");
            Assert.That((await ClientLayerOffset(plainPumpUid) - expectedPlain).Length(), Is.LessThan(0.0001f),
                "An anchored pump off a source should keep its plain layer offset.");
            Assert.That(SEntMan.System<SharedAppearanceSystem>().TryGetData<bool>(pumpUid, KsLiquidPumpVisuals.OnSource, out var onSource) && onSource,
                Is.True, "An anchored pump on its source should report OnSource.");

            await Server.WaitPost(() => Transform.Unanchor(pumpUid));
            await RunTicks(5);
            Assert.That((await ClientLayerOffset(pumpUid) - expectedPlain).Length(), Is.LessThan(0.0001f),
                "An unanchored pump should drop back to its plain layer offset.");
            Assert.That(SEntMan.System<SharedAppearanceSystem>().TryGetData<bool>(pumpUid, KsLiquidPumpVisuals.OnSource, out var offSource) && !offSource,
                Is.True, "An unanchored pump should clear OnSource.");
        }

    }

}

/// <summary>
///     Content guard for the geyser prototypes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLiquidPumpSourceComponent))]
public sealed class KsLiquidPumpContentTests : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task GeyserNoLongerConnectsDirectlyToPipes()
    {
        var server = Pair.Server;
        await server.WaitAssertion(() =>
        {
            var protoMan = Pair.Server.ProtoMan;
            var factory = SEntMan.ComponentFactory;
            var geyserCount = 0;

            using (Assert.EnterMultipleScope())
            {
                foreach (var prototype in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract || !prototype.HasComponent<KsLiquidPumpSourceComponent>(factory))
                        continue;

                    geyserCount++;
                    Assert.That(prototype.HasComponent<PlumbingOutletComponent>(factory), Is.False, $"{prototype.ID} still has a plumbing outlet.");
                    Assert.That(prototype.HasComponent<NodeContainerComponent>(factory), Is.False, $"{prototype.ID} still has plumbing nodes.");
                    Assert.That(prototype.HasComponent<PlumbingDeviceComponent>(factory), Is.False, $"{prototype.ID} is still a plumbing device.");
                }

                Assert.That(geyserCount, Is.GreaterThan(0), "No concrete geyser prototypes carry KsLiquidPumpSourceComponent.");
            }
        });
    }
}
