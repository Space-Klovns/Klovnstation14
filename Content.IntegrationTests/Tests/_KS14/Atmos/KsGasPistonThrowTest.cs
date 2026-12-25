#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     A gas piston throws whoever is in its way the way it extends, however the grid it is on is turned.
/// </summary>
public sealed class KsGasPistonThrowTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <summary>
    ///     The live content: the machine players build, and an ordinary mob in front of it.
    /// </summary>
    private static readonly EntProtoId LivePiston = "PneumaticHammer";
    private static readonly EntProtoId LiveMob = "MobHuman";
    private static readonly EntProtoId LiveGhost = "MobObserver";

    private const string Piston = "KsGasPistonThrowTestPiston";
    private const string Victim = "KsGasPistonThrowTestVictim";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGasPistonThrowTestPiston
  components:
  - type: Transform
    anchored: true
    noRot: false
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      piston:
        shape: !type:PhysShapeAabb
          bounds: ""-0.25,-1.45,0.25,-0.5""
        mask:
        - MachineMask
        layer:
        - MachineLayer
        hard: false
  - type: GasPiston
    inletName: pipe
    fixtureId: piston
    pressureRange: 10,1000
    maxThrowForce: 20
    blockedTileOffset: 0,-1
    minimumDamage:
      types:
        Blunt: 5
    maximumDamage:
      types:
        Blunt: 10
  - type: Appearance
  - type: NodeContainer
    nodes:
      pipe: !type:PipeNode
        nodeGroupID: Pipe
        pipeDirection: North
        volume: 20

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
        - MobMask
        layer:
        - MobLayer
";

    [TestCase(0)]
    [TestCase(90)]
    public async Task TestThrowsTheWayItExtends(int gridDegrees)
    {
        var (pistonUid, victimUid) = await SpawnInTheWay(Piston, Victim, gridDegrees);
        await Extend(pistonUid);

        await Server.WaitAssertion(() =>
        {
            var transformSystem = Server.EntMan.System<SharedTransformSystem>();
            var way = transformSystem.GetWorldPosition(victimUid) - transformSystem.GetWorldPosition(pistonUid);
            var velocity = Server.EntMan.GetComponent<PhysicsComponent>(victimUid).LinearVelocity;

            Assert.That(velocity.Length(), Is.GreaterThan(0f), "the victim should be thrown");
            Assert.That(Vector2.Dot(Vector2.Normalize(velocity), Vector2.Normalize(way)), Is.GreaterThan(0.99f),
                $"it should be thrown the way the piston extends, {way}, not {velocity}");
        });
    }

    /// <summary>
    ///     The pneumatic hammer hurts and throws a person standing in its way, as its description warns.
    /// </summary>
    [Test]
    public async Task TestLivePistonHitsAPerson()
    {
        var (pistonUid, victimUid) = await SpawnInTheWay(LivePiston, LiveMob, gridDegrees: 0);
        var damageableSystem = Server.EntMan.System<DamageableSystem>();
        var damageBefore = FixedPoint2.Zero;

        await Server.WaitPost(() => damageBefore = damageableSystem.GetTotalDamage(victimUid));
        await Extend(pistonUid);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(damageableSystem.GetTotalDamage(victimUid), Is.GreaterThan(damageBefore), "the piston should hurt a person in its way");
                Assert.That(Server.EntMan.GetComponent<PhysicsComponent>(victimUid).LinearVelocity.Length(), Is.GreaterThan(0f),
                    "the piston should throw a person in its way");
            });
        });
    }

    /// <summary>
    ///     A ghost is not in its way, nor is anyone whose collision is off, as when carried: throwing them would turn it on.
    /// </summary>
    [Test]
    public async Task TestLivePistonSparesWhatDoesNotCollide()
    {
        var entManager = Server.EntMan;
        var physicsSystem = entManager.System<SharedPhysicsSystem>();
        var damageableSystem = entManager.System<DamageableSystem>();
        var (pistonUid, hitUid) = await SpawnInTheWay(LivePiston, LiveMob, gridDegrees: 0);
        EntityUid carriedUid = default, ghostUid = default;
        FixedPoint2 hitBefore = default, carriedBefore = default;

        await Server.WaitPost(() =>
        {
            var coordinates = entManager.GetComponent<TransformComponent>(hitUid).Coordinates;
            carriedUid = entManager.SpawnEntity(LiveMob, coordinates);
            physicsSystem.SetCanCollide(carriedUid, false);
            ghostUid = entManager.SpawnEntity(LiveGhost, coordinates);
            hitBefore = damageableSystem.GetTotalDamage(hitUid);
            carriedBefore = damageableSystem.GetTotalDamage(carriedUid);
        });

        await Extend(pistonUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(damageableSystem.GetTotalDamage(hitUid), Is.GreaterThan(hitBefore), "whoever collides should be hit, as ever");

            var carriedPhysicsComponent = entManager.GetComponent<PhysicsComponent>(carriedUid);
            Assert.Multiple(() =>
            {
                Assert.That(damageableSystem.GetTotalDamage(carriedUid), Is.EqualTo(carriedBefore), "one with its collision off was hurt");
                Assert.That(carriedPhysicsComponent.LinearVelocity, Is.EqualTo(Vector2.Zero), "one with its collision off was thrown");
                Assert.That(carriedPhysicsComponent.CanCollide, Is.False, "its collision was turned back on");
                Assert.That(entManager.GetComponent<PhysicsComponent>(ghostUid).LinearVelocity, Is.EqualTo(Vector2.Zero), "the ghost was thrown");
            });
        });
    }

    /// <summary>
    ///     A piston on a grid turned by <paramref name="gridDegrees"/>, and a victim on the tile it extends to.
    /// </summary>
    private async Task<(EntityUid PistonUid, EntityUid VictimUid)> SpawnInTheWay(string piston, string victim, int gridDegrees)
    {
        var entManager = Server.EntMan;
        var map = await Pair.CreateTestMap();
        EntityUid pistonUid = default, victimUid = default;

        await Server.WaitPost(() =>
        {
            entManager.System<SharedTransformSystem>().SetWorldRotation(map.Grid.Owner, Angle.FromDegrees(gridDegrees));

            var middle = new Vector2(0.5f, 0.5f);
            pistonUid = entManager.SpawnEntity(piston, new EntityCoordinates(map.Grid, middle));
            var offset = entManager.GetComponent<GasPistonComponent>(pistonUid).BlockedTileOffset;
            victimUid = entManager.SpawnEntity(victim, new EntityCoordinates(map.Grid, middle + offset));
        });

        await Pair.RunTicksSync(5); // for the pipe net and the physics to know of them
        return (pistonUid, victimUid);
    }

    /// <summary>
    ///     Fills the piston with gas, so that it extends.
    /// </summary>
    private async Task Extend(EntityUid pistonUid)
    {
        var entManager = Server.EntMan;

        await Server.WaitAssertion(() =>
        {
            var pistonComponent = entManager.GetComponent<GasPistonComponent>(pistonUid);
            Assert.That(entManager.System<NodeContainerSystem>().TryGetNode(pistonUid, pistonComponent.InletName, out PipeNode? inlet));
            inlet!.Air.Temperature = Atmospherics.T20C;
            inlet.Air.AdjustMoles(Gas.Nitrogen, 100f);

            var ev = new AtmosDeviceUpdateEvent(1f, null, null);
            entManager.EventBus.RaiseLocalEvent(pistonUid, ref ev);

            Assert.That(pistonComponent.Extended, "the piston should have extended");
        });
    }
}
