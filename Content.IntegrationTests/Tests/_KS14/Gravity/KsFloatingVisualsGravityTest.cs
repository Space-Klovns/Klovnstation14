using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Gravity;

[TestOf(typeof(SharedFloatingVisualizerSystem))]
public sealed class KsFloatingVisualsGravityTest : InteractionTest
{
    private const string FloatMob = "KsFloatingVisualsTestMob";
    private const string AnimationKey = "gravity";

    protected override string PlayerPrototype => FloatMob;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsFloatingVisualsTestMob
  components:
  - type: Sprite
  - type: Physics
    bodyType: Dynamic
  - type: GravityAffected
  - type: FloatingVisuals
";

    [Test]
    public async Task FloatAnimationStopsAndOffsetIsRestoredWhenGravityReturns()
    {
        var animationSystem = CEntMan.System<AnimationPlayerSystem>();

        // The map has no gravity, so the mob is weightless and floating.
        await RunTicks(20);
        Assert.That(animationSystem.HasRunningAnimation(CPlayer, AnimationKey), Is.True, "mob should be floating");
        Assert.That(CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset, Is.Not.EqualTo(Vector2.Zero),
            "the float animation should have moved the sprite");

        await Server.WaitPost(() =>
        {
            var gravity = SEntMan.EnsureComponent<GravityComponent>(MapData.Grid);
            SEntMan.System<GravitySystem>().EnableGravity(MapData.Grid, gravity);
        });
        await RunTicks(5);

        Assert.That(SEntMan.GetComponent<GravityAffectedComponent>(SPlayer).Weightless, Is.False);
        Assert.That(animationSystem.HasRunningAnimation(CPlayer, AnimationKey), Is.False,
            "the float animation should stop when gravity returns");
        var offset = CEntMan.GetComponent<SpriteComponent>(CPlayer).Offset;
        Assert.That(offset.Length(), Is.LessThan(1e-4f), "the sprite offset should be restored");
    }
}
