#nullable enable
using Content.IntegrationTests.Tests.Movement;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Climbing;

/// <summary>
///     A climber is drawn over whichever climbable it stands on now, not the one it climbed: walked from a low one onto a
///         high one beside it, it is drawn over the high one, and back over the low one on the way back.
/// </summary>
[TestOf(typeof(ClimbSystem))]
public sealed class KsClimbDrawDepthTest : MovementTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsClimbDrawDepthTestLow
  components:
  - type: Sprite
    drawdepth: Mobs
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - TableMask
        layer:
        - TableLayer
  - type: Climbable

- type: entity
  parent: KsClimbDrawDepthTestLow
  id: KsClimbDrawDepthTestHigh
  components:
  - type: Sprite
    drawdepth: Overdoors
";

    private readonly string _low = "KsClimbDrawDepthTestLow";
    private readonly string _high = "KsClimbDrawDepthTestHigh";

    [Test]
    public async Task DrawDepthFollowsTheClimbableUnderfoot()
    {
        var low = await SpawnTarget(_low);
        var high = await SpawnTarget(_high, SEntMan.GetNetCoordinates(ToServer(TargetCoords).Offset(new System.Numerics.Vector2(1f, 0f))));
        await RunTicks(5);

        int ClientDepth(NetEntity netEntity) => CEntMan.GetComponent<SpriteComponent>(ToClient(netEntity)).DrawDepth;
        var climbSystem = SEntMan.System<ClimbSystem>();
        bool ServerOn(NetEntity netEntity) => climbSystem.KsIsClimbingOn(ToServer(Player), ToServer(netEntity));

        var originalDepth = 0;
        await Client.WaitPost(() => originalDepth = ClientDepth(Player));

        await Server.WaitPost(() => climbSystem.TryClimb(ToServer(Player), ToServer(Player), ToServer(low), out _));
        await AwaitDoAfters();
        await RunTicks(10);
        Assert.That(Comp<ClimbingComponent>(Player).IsClimbing, Is.True, "precondition: climbed the low one");
        await Server.WaitAssertion(() => Assert.That(ServerOn(low), Is.True, "the server has it on the low one"));
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(low) + 1), "drawn over the low one"));

        // Onto the high one, without climbing again.
        await Move(DirectionFlag.East, 0.3f);
        await RunTicks(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Comp<ClimbingComponent>(Player).IsClimbing, Is.True, "still climbing");
            Assert.That(ServerOn(high), Is.True, "the server has it on the high one");
        });
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(high) + 1), "drawn over the high one"));

        // Back onto the low one only.
        await Move(DirectionFlag.West, 0.3f);
        await RunTicks(10);
        await Server.WaitAssertion(() =>
            Assert.That(ServerOn(high) || !ServerOn(low), Is.False, "the server has it on the low one only"));
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(low) + 1), "drawn over the low one again"));

        // Off.
        await Move(DirectionFlag.West, 0.6f);
        await RunTicks(10);
        Assert.That(Comp<ClimbingComponent>(Player).IsClimbing, Is.False, "precondition: climbed off");
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(originalDepth), "its own depth back"));
    }

    /// <summary>
    ///     A climber that dies on a high climbable, is taken off it dead and revived on the floor is drawn at its own depth
    ///         again: the corpse's depth and the climb's raise don't save each other. Dead on the climbable, it is still
    ///         drawn over it.
    /// </summary>
    [Test]
    public async Task RevivedOffTheClimbableGetsItsOwnDepth()
    {
        var high = await SpawnTarget(_high);
        await RunTicks(5);

        int ClientDepth(NetEntity netEntity) => CEntMan.GetComponent<SpriteComponent>(ToClient(netEntity)).DrawDepth;
        var climbSystem = SEntMan.System<ClimbSystem>();
        var mobStateSystem = SEntMan.System<MobStateSystem>();

        var originalDepth = 0;
        await Client.WaitPost(() => originalDepth = ClientDepth(Player));

        await Server.WaitPost(() => climbSystem.TryClimb(ToServer(Player), ToServer(Player), ToServer(high), out _));
        await AwaitDoAfters();
        await RunTicks(10);
        await Server.WaitAssertion(() =>
            Assert.That(climbSystem.KsIsClimbingOn(ToServer(Player), ToServer(high)), Is.True, "precondition: on the high one"));
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(high) + 1), "precondition: drawn over it"));

        await Server.WaitPost(() => mobStateSystem.ChangeMobState(ToServer(Player), MobState.Dead));
        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(high) + 1), "dead on it, still drawn over it"));

        // Taken off it, dead.
        await Server.WaitPost(() => climbSystem.KsStopClimb(ToServer(Player)));
        await RunTicks(10);
        await Server.WaitAssertion(() =>
            Assert.That(climbSystem.KsIsClimbingOn(ToServer(Player), ToServer(high)), Is.False, "precondition: off it"));
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.LessThan(originalDepth), "a corpse off it is drawn as one"));

        await Server.WaitPost(() => mobStateSystem.ChangeMobState(ToServer(Player), MobState.Alive));
        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(originalDepth), "revived on the floor, its own depth back"));
    }
}
