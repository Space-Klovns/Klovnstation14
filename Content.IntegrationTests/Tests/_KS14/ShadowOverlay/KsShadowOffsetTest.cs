#nullable enable
using System.Numerics;
using Content.Client._KS14.ShadowOverlay;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.ShadowOverlay;

/// <summary>
///     A shadow is drawn displaced by its sprite's offset, so a mob raised on a table takes its shadow up with it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsShadowOverlay))]
public sealed class KsShadowOffsetTest : GameTest
{
    [Test]
    public async Task ShadowFollowsSpriteOffset()
    {
        var pair = Pair;
        await pair.Client.WaitAssertion(() =>
        {
            var entMan = pair.Client.EntMan;
            var uid = entMan.Spawn();
            var spriteComponent = entMan.AddComponent<SpriteComponent>(uid);
            var spriteSystem = entMan.System<SpriteSystem>();
            var lift = new Vector2(0f, 0.25f);

            spriteSystem.SetOffset((uid, spriteComponent), lift);
            spriteSystem.SetRotation((uid, spriteComponent), Angle.Zero);

            // Entity-frame offset: a turned entity turns it, the sprite's own rotation does not.
            spriteSystem.SetRotation((uid, spriteComponent), Angle.FromDegrees(90));
            var turnedEntity = KsShadowOverlay.GetSpriteOffset(spriteComponent, Angle.FromDegrees(90), Angle.Zero);
            Assert.That(turnedEntity.X, Is.EqualTo(-0.25f).Within(0.001f));
            Assert.That(turnedEntity.Y, Is.EqualTo(0f).Within(0.001f));

            var turnedSprite = KsShadowOverlay.GetSpriteOffset(spriteComponent, Angle.Zero, Angle.Zero);
            Assert.That(turnedSprite, Is.EqualTo(lift).Using<Vector2>((a, b) => (a - b).Length() < 0.001f ? 0 : 1));

            spriteComponent.NoRotation = true;
            var screen = KsShadowOverlay.GetSpriteOffset(spriteComponent, Angle.FromDegrees(90), Angle.FromDegrees(90));
            Assert.That(screen.X, Is.EqualTo(0.25f).Within(0.001f), "a no-rotation sprite turns against the eye");
            Assert.That(screen.Y, Is.EqualTo(0f).Within(0.001f));

            entMan.DeleteEntity(uid);
        });
    }
}
