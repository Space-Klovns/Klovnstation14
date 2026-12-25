#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     A gas piston throws whoever is in its way the way it extends, however the grid it is on is turned.
/// </summary>
public sealed class KsGasPistonThrowTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Piston = "PneumaticHammer";
    private const string Victim = "KsGasPistonThrowTestVictim";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGasPistonThrowTestVictim
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeCircle
          radius: 0.35
        density: 185
        mask:
        - LargeMobMask
        layer:
        - LargeMobLayer
";

    [TestCase(0)]
    [TestCase(90)]
    public async Task TestThrowsTheWayItExtends(int gridDegrees)
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();

        var transformSystem = entManager.System<SharedTransformSystem>();
        EntityUid pistonUid = default, victimUid = default;

        await Server.WaitPost(() =>
        {
            transformSystem.SetWorldRotation(map.Grid.Owner, Angle.FromDegrees(gridDegrees));

            var middle = new Vector2(0.5f, 0.5f);
            pistonUid = entManager.SpawnEntity(Piston, new EntityCoordinates(map.Grid, middle));
            var offset = entManager.GetComponent<GasPistonComponent>(pistonUid).BlockedTileOffset;
            victimUid = entManager.SpawnEntity(Victim, new EntityCoordinates(map.Grid, middle + offset));
        });

        await Pair.RunTicksSync(5); // for the pipe net and the physics to know of them

        await Server.WaitAssertion(() =>
        {
            var pistonComponent = entManager.GetComponent<GasPistonComponent>(pistonUid);
            Assert.That(entManager.System<NodeContainerSystem>().TryGetNode(pistonUid, pistonComponent.InletName, out PipeNode? inlet));
            inlet!.Air.Temperature = Atmospherics.T20C;
            inlet.Air.AdjustMoles(Gas.Nitrogen, 100f);

            var ev = new AtmosDeviceUpdateEvent(1f, null, null);
            entManager.EventBus.RaiseLocalEvent(pistonUid, ref ev);

            Assert.That(pistonComponent.Extended, "the piston should have extended");

            var way = transformSystem.GetWorldPosition(victimUid) - transformSystem.GetWorldPosition(pistonUid);
            var velocity = entManager.GetComponent<PhysicsComponent>(victimUid).LinearVelocity;

            Assert.That(velocity.Length(), Is.GreaterThan(0f), "the victim should be thrown");
            Assert.That(Vector2.Dot(Vector2.Normalize(velocity), Vector2.Normalize(way)), Is.GreaterThan(0.99f),
                $"it should be thrown the way the piston extends, {way}, not {velocity}");
        });
    }
}
