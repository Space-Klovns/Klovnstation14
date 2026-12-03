#nullable enable
using System.Numerics;
using Content.Client._KS14.Standing;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Systems;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Buckle;

/// <summary>
///     A buckled entity is drawn under a strap that faces away from the screen, and its draw depth survives everything else
///         that changes it meanwhile: death, lying down, climbing, a buckle that reaches the client only as state.
/// </summary>
/// <remarks>
///     The server buckles and unbuckles in every test, so the client sees it as state, as it does for anyone buckled by
///         someone else; the client's own prediction raises the buckle events but a spectator's never does.
/// </remarks>
[TestFixture]
[TestOf(typeof(BuckleComponent))]
public sealed class KsBuckleDrawDepthTest : MovementTest
{
    // A human, with the death visuals that move a corpse's draw depth (animals have them; humans only lie down).
    protected override string PlayerPrototype => "KsBuckleDrawDepthTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsBuckleDrawDepthTestMob
  parent: MobHuman
  components:
  - type: DamageStateVisuals
    states:
      Alive: {}
      Dead: {}

- type: entity
  id: KsBuckleDrawDepthTestChair
  components:
  - type: Sprite
    drawdepth: Objects
  - type: Strap

- type: entity
  id: KsBuckleDrawDepthTestTable
  components:
  - type: Sprite
    drawdepth: Overdoors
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
";

    private readonly string _chair = "KsBuckleDrawDepthTestChair";
    private readonly string _table = "KsBuckleDrawDepthTestTable";

    private int ClientDepth(NetEntity netEntity) => CEntMan.GetComponent<SpriteComponent>(ToClient(netEntity)).DrawDepth;

    private int OriginalDepth;

    /// <summary>
    ///     Whether the client also buckles and unbuckles itself, as the player doing it to themselves would: its own
    ///         prediction raises the buckle events, which a client that only receives the state never sees.
    /// </summary>
    private bool _predicted;

    private static int Depth(DrawDepth depth) => (int) depth;

    /// <summary>
    ///     A chair the player sits in, turned so that the client sees it facing north whatever its eye's rotation.
    /// </summary>
    private async Task<NetEntity> SpawnChairAsync(bool predicted, bool facingNorth = true)
    {
        _predicted = predicted;
        var chair = await Spawn(_chair, TargetCoords);
        await SetChairFacingAsync(chair, facingNorth);
        await Client.WaitPost(() => OriginalDepth = ClientDepth(Player));
        return chair;
    }

    private async Task SetChairFacingAsync(NetEntity chair, bool north)
    {
        var eyeRotation = Angle.Zero;
        await Client.WaitPost(() => eyeRotation = Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation);

        var rotation = north ? Angle.FromDegrees(180) - eyeRotation : Angle.Zero - eyeRotation;
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetLocalRotation(ToServer(chair), rotation));
        await RunTicks(10);
    }

    private async Task BuckleAsync(NetEntity chair)
    {
        if (_predicted)
        {
            await Client.WaitPost(() =>
                CEntMan.System<SharedBuckleSystem>().TryBuckle(CPlayer, CPlayer, ToClient(chair)));
        }

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(ToServer(Player), ToServer(Player), ToServer(chair)), Is.True, "buckled"));
        await RunTicks(10);
    }

    private async Task UnbuckleAsync()
    {
        await RunTicks(15);
        if (_predicted)
            await Client.WaitPost(() => CEntMan.System<SharedBuckleSystem>().TryUnbuckle(CPlayer, null));

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryUnbuckle(ToServer(Player), null), Is.True, "unbuckled"));
        await RunTicks(10);
    }

    private async Task SetMobStateAsync(MobState state)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<MobStateSystem>().ChangeMobState(ToServer(Player), state);
            if (state == MobState.Alive)
                SEntMan.System<StandingStateSystem>().Stand(ToServer(Player), force: true);
        });
        await RunTicks(10);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BuckledToAChairFacingNorthIsDrawnUnderIt(bool predicted)
    {
        var chair = await SpawnChairAsync(predicted);

        await BuckleAsync(chair);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(chair) - 1), "buckled to a chair facing north: under it"));

        await UnbuckleAsync();
        await Client.WaitAssertion(() => Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "its own depth back"));
    }

    [Test]
    public async Task ChairTurningNorthAndAwayAgainFollows()
    {
        var chair = await SpawnChairAsync(predicted: false, facingNorth: false);

        await BuckleAsync(chair);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "facing away from north: its own depth"));

        await SetChairFacingAsync(chair, north: true);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(chair) - 1), "turned north: under it"));

        await SetChairFacingAsync(chair, north: false);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "turned away again: its own depth"));
    }

    /// <summary>
    ///     Killed in the chair, taken out dead and revived: a corpse is drawn as one in and out of the chair, and
    ///         revived it has its own depth, not the chair's or the corpse's.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DyingInTheChairAndBeingRevivedOutOfItGetsItsOwnDepth(bool predicted)
    {
        var chair = await SpawnChairAsync(predicted);
        await BuckleAsync(chair);

        await SetMobStateAsync(MobState.Dead);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(Depth(DrawDepth.DeadMobs)), "dead in the chair: drawn as a corpse"));

        await UnbuckleAsync();
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(Depth(DrawDepth.DeadMobs)), "a corpse out of the chair is drawn as one"));

        await SetMobStateAsync(MobState.Alive);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "revived out of the chair: its own depth"));
    }

    /// <summary>
    ///     Unbuckled while lying down (critical): drawn as lying down, not at the standing depth the buckle saved, and its
    ///         own depth once it stands.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UnbuckledWhileLyingDownIsDrawnLyingDown(bool predicted)
    {
        var chair = await SpawnChairAsync(predicted);
        await BuckleAsync(chair);

        await SetMobStateAsync(MobState.Critical);
        await UnbuckleAsync();
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(Depth(KsDownedDrawDepthSystem.DownedDrawDepth)), "lying down out of the chair"));

        await SetMobStateAsync(MobState.Alive);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "up again: its own depth"));
    }

    /// <summary>
    ///     Buckled while already lying down, stood up in the chair and unbuckled: drawn as lying where it lies, and its own depth
    ///         once it stands, not the lying depth the buckle saved.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BuckledWhileLyingDownAndUnbuckledStandingGetsItsOwnDepth(bool predicted)
    {
        var chair = await SpawnChairAsync(predicted);
        await SetMobStateAsync(MobState.Critical);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(Depth(KsDownedDrawDepthSystem.DownedDrawDepth)), "precondition: lying down"));

        await BuckleAsync(chair);
        await SetMobStateAsync(MobState.Alive);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(chair) - 1), "up in the chair: under it"));

        // Still knocked down from the fall: out of the chair it lies, and is drawn so.
        await UnbuckleAsync();
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(Depth(KsDownedDrawDepthSystem.DownedDrawDepth)), "out of the chair, lying"));

        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Stand(ToServer(Player), force: true));
        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "up again: its own depth"));
    }

    /// <summary>
    ///     Climbed onto a table and buckled to a chair on it: the buckle ends the climb, and the draw depth the climb raised
    ///         it to is not what it goes back to when it is unbuckled.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BuckledWhileClimbingGetsItsOwnDepthBack(bool predicted)
    {
        var table = await SpawnTarget(_table);
        _predicted = predicted;
        var chair = await Spawn(_chair, TargetCoords);
        await SetChairFacingAsync(chair, north: true);
        await Client.WaitPost(() => OriginalDepth = ClientDepth(Player));

        var climbSystem = SEntMan.System<ClimbSystem>();
        await Server.WaitPost(() => climbSystem.TryClimb(ToServer(Player), ToServer(Player), ToServer(table), out _));
        await AwaitDoAfters();
        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(table) + 1), "precondition: drawn over the table"));

        await BuckleAsync(chair);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(ClientDepth(chair) - 1), "buckled, the climb over: under the chair"));

        await UnbuckleAsync();
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(Player), Is.EqualTo(OriginalDepth), "out of the chair: its own depth"));
    }
}
