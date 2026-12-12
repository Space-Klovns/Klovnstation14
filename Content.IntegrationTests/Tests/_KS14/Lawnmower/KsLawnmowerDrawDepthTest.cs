#nullable enable
using Content.Client._KS14.SpriteDepth;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared.Buckle;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Lawnmower;

/// <summary>
///     A mower is drawn over mobs, except facing north on the screen, where its rider is drawn over it; so is whoever sits
///         in a chair. The screen's north is the eye's and the grid's: turning either turns the thing's side with no event
///         of its own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsDrawDepthSystem))]
public sealed class KsLawnmowerDrawDepthTest : MovementTest
{
    private static readonly EntProtoId Mower = "KsLawnmower";
    private static readonly EntProtoId Chair = "Chair";

    private int ClientDepth(NetEntity netEntity) => CEntMan.GetComponent<SpriteComponent>(ToClient(netEntity)).DrawDepth;

    private Task SetMowerScreenNorth(NetEntity mower, bool north) => SetNorth(mower, north);

    private async Task SetNorth(NetEntity mower, bool north)
    {
        var eyeRotation = Angle.Zero;
        await Client.WaitPost(() => eyeRotation = Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation);

        var rotation = north ? Angle.FromDegrees(180) - eyeRotation : Angle.Zero - eyeRotation;
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetLocalRotation(ToServer(mower), rotation));
        await RunTicks(10);
    }

    [Test]
    public async Task MowerFacingNorthOnTheScreenIsDrawnUnderItsRiderAndFollowsTheEye()
    {
        var mower = await Spawn(Mower, TargetCoords);
        var overMobs = (int) DrawDepth.Mobs;
        await SetMowerScreenNorth(mower, north: false);
        var otherDepth = 0;
        await Client.WaitPost(() => otherDepth = ClientDepth(mower));
        Assert.That(otherDepth, Is.GreaterThan(overMobs), "facing away from north: over mobs");

        await SetMowerScreenNorth(mower, north: true);
        await Client.WaitAssertion(() =>
            Assert.That(ClientDepth(mower), Is.EqualTo(overMobs - 1), "facing north: under its rider"));

        // The eye turns a quarter: the mower is no longer on the screen's north side, and did not move. The game's own
        //      camera resets the eye each frame in a test, so the frame the system sees is made here.
        await Client.WaitAssertion(() =>
        {
            Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation = Angle.FromDegrees(90);
            CEntMan.System<KsDrawDepthSystem>().FrameUpdate(0f);
            Assert.That(ClientDepth(mower), Is.EqualTo(otherDepth), "the eye turned: over mobs again");
        });
    }

    /// <summary>
    ///     A parked mower on a grid that turns has not moved relative to its grid, and gets no event. (The game's camera
    ///         turns the eye with the grid it follows, which cancels this out for whoever is on it; the eye is held still
    ///         here, as for anyone watching a grid they are not on.)
    /// </summary>
    [Test]
    public async Task TurningTheGridTurnsTheMowersSideOfTheScreen()
    {
        var mower = await Spawn(Mower, TargetCoords);
        await SetMowerScreenNorth(mower, north: false);
        var overMobs = (int) DrawDepth.Mobs;
        var otherDepth = 0;
        var eyeRotation = Angle.Zero;
        await Client.WaitPost(() =>
        {
            otherDepth = ClientDepth(mower);
            eyeRotation = Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation;
        });

        async Task TurnGridAndWatch(Angle rotation, int expectedDepth, string message)
        {
            await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetLocalRotation(MapData.Grid, rotation));
            await RunTicks(10);
            // The game's own frames don't run in a test: the frame the system sees is made here.
            await Client.WaitAssertion(() =>
            {
                Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation = eyeRotation;
                CEntMan.System<KsDrawDepthSystem>().FrameUpdate(0f);
                Assert.That(ClientDepth(mower), Is.EqualTo(expectedDepth), message);
            });
        }

        await TurnGridAndWatch(Angle.FromDegrees(180), overMobs - 1, "the grid turned the mower to face north");
        await TurnGridAndWatch(Angle.Zero, otherDepth, "and the grid turning back took it back");
    }

    /// <summary>
    ///     Whoever is buckled to a chair is drawn under it facing north, and the eye turning changes that.
    /// </summary>
    [Test]
    public async Task ChairFacingNorthDrawsItsOccupantUnderItAndFollowsTheEye()
    {
        var chair = await Spawn(Chair, TargetCoords);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(SPlayer, SPlayer, ToServer(chair)), Is.True));

        await SetNorth(chair, north: false);
        var otherDepth = 0;
        await Client.WaitPost(() => otherDepth = ClientDepth(Player));

        await SetNorth(chair, north: true);
        var chairDepth = 0;
        await Client.WaitAssertion(() =>
        {
            chairDepth = CEntMan.GetComponent<SpriteComponent>(ToClient(chair)).DrawDepth;
            Assert.That(ClientDepth(Player), Is.EqualTo(chairDepth - 1), "facing north: under the chair");
        });

        await Client.WaitAssertion(() =>
        {
            Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation = Angle.FromDegrees(90);
            CEntMan.System<KsDrawDepthSystem>().FrameUpdate(0f);
            Assert.That(ClientDepth(Player), Is.EqualTo(otherDepth), "the eye turned: back to its own depth");
        });
    }
}
