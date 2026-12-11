#nullable enable
using Content.Client._KS14.Lawnmower;
using Content.IntegrationTests.Tests.Movement;
using Content.Shared._KS14.Lawnmower;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Lawnmower;

/// <summary>
///     A mower is drawn over mobs, except facing north on the screen, where its rider is drawn over it. The screen's north
///         is the eye's: turning the eye turns the mower's side with no event of the mower's own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLawnmowerDrawDepthSystem))]
public sealed class KsLawnmowerDrawDepthTest : MovementTest
{
    private static readonly EntProtoId Mower = "KsLawnmower";

    private int ClientDepth(NetEntity netEntity) => CEntMan.GetComponent<SpriteComponent>(ToClient(netEntity)).DrawDepth;

    private async Task SetMowerScreenNorth(NetEntity mower, bool north)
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
            CEntMan.System<KsLawnmowerDrawDepthSystem>().FrameUpdate(0f);
            Assert.That(ClientDepth(mower), Is.EqualTo(otherDepth), "the eye turned: over mobs again");
        });
    }
}
