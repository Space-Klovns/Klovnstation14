#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Doors.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Doors;

/// <summary>
///     A door the client sees shut while its opening animation still plays is shown closing, not opening again.
/// </summary>
public sealed class KsDoorInterruptedAnimationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestInterruptedDoor
  components:
  - type: Sprite
    sprite: Structures/Doors/Airlocks/Standard/firelock.rsi
    layers:
    - state: closed
      map: [""enum.DoorVisualLayers.Base""]
  - type: Appearance
  - type: AnimationPlayer
  - type: Door
";

    [Test]
    public async Task ClosedWhileOpeningPlaysTheClosingAnimation()
    {
        var entityManager = Client.EntMan;
        EntityUid doorUid = default;

        await Client.WaitPost(() =>
        {
            doorUid = entityManager.SpawnEntity("KsTestInterruptedDoor", MapCoordinates.Nullspace);

            var door = entityManager.GetComponent<DoorComponent>(doorUid);
            entityManager.System<AnimationPlayerSystem>()
                .Play(doorUid, (Robust.Client.Animations.Animation)door.OpeningAnimation, DoorComponent.OpenKey);
            entityManager.System<SharedAppearanceSystem>().SetData(doorUid, DoorVisuals.State, DoorState.Closed);
        });
        // Long enough for the appearance change and an animation frame, shorter than the animation.
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var door = entityManager.GetComponent<DoorComponent>(doorUid);
            var animationSystem = entityManager.System<AnimationPlayerSystem>();
            var spriteSystem = entityManager.System<SpriteSystem>();
            var sprite = entityManager.GetComponent<SpriteComponent>(doorUid);

            Assert.That(animationSystem.HasRunningAnimation(doorUid, DoorComponent.CloseKey), Is.True, "no closing playback");
            Assert.That(animationSystem.HasRunningAnimation(doorUid, DoorComponent.OpenKey), Is.False);
            var baseLayer = spriteSystem.LayerMapGet((doorUid, sprite), DoorVisualLayers.Base);
            Assert.That(spriteSystem.LayerGetRsiState((doorUid, sprite), baseLayer).Name,
                Is.EqualTo(door.ClosingSpriteState), "the door shutting is not shown closing");

            entityManager.DeleteEntity(doorUid);
        });
    }
}
