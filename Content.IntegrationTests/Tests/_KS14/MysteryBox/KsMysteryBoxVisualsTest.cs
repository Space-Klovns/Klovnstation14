#nullable enable
using Content.Client._KS14.MysteryBox;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.MysteryBox;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MysteryBox;

/// <summary>
///     The mystery box's client visuals: the prize prop rises and swaps its texture while the box is open, and
///         hides once the box closes. A headless client still runs <c>FrameUpdate</c>, so the layer state is real.
/// </summary>
[TestOf(typeof(KsMysteryBoxSystem))]
public sealed class KsMysteryBoxVisualsTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMysteryVisualPrize
  components:
  - type: Item
  - type: Sprite

- type: entity
  id: KsTestMysteryVisualBox
  parent: KsBaseMysteryBox
  components:
  - type: KsMysteryBox
    prizes:
    - KsTestMysteryVisualPrize
";

    private readonly EntProtoId _box = "KsTestMysteryVisualBox";

    [Test]
    public async Task PrizePropRisesWhileOpenAndHidesOnceClosed()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();
        var clientBox = ToClient(Target!.Value);

        var startScale = box.PrizeStartScale;
        var startOffset = box.PrizeStartOffset;
        var endOffset = box.PrizeEndOffset;

        await Interact();

        // Midway through choosing the prop is rising between its start and end poses.
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds / 2));

        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientBox);
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var layer = (SpriteComponent.Layer)sprite[spriteSystem.LayerMapGet((clientBox, sprite), KsMysteryBoxLayers.Prize)];
            Assert.That(layer.Visible, Is.True, "the prize prop should be visible while the box is open");
            Assert.That(layer.Scale.X, Is.GreaterThan(startScale).And.LessThan(1f));
            Assert.That(layer.Offset.Y, Is.GreaterThan(startOffset).And.LessThan(endOffset));
        });

        // Once the offer expires and the box closes, the prop is hidden again.
        var total = box.ChooseDuration + box.PresentDuration + box.ExpireDuration;
        await RunSeconds((float)(total.TotalSeconds + 0.1));

        await Client.WaitAssertion(() =>
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientBox);
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var layer = (SpriteComponent.Layer)sprite[spriteSystem.LayerMapGet((clientBox, sprite), KsMysteryBoxLayers.Prize)];
            Assert.That(layer.Visible, Is.False, "the prize prop should hide once the box closes");
        });
    }

    [Test]
    public async Task ClientClampsARollScheduleLongerThanItsRolls()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();
        var clientBoxUid = ToClient(Target!.Value);

        await Interact();

        // Run well past the point where every roll has changed, so the shown roll is the last one.
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 1.0));

        await Client.WaitAssertion(() =>
        {
            var clientBox = CEntMan.GetComponent<KsMysteryBoxComponent>(clientBoxUid);
            // Simulate the desync the clamp exists for: a roll schedule longer than the networked rolls.
            clientBox.RollTimes = KsSharedMysteryBoxSystem.GetRollTimes(TimeSpan.FromSeconds(100));
            clientBox.ShownRoll = -2;
        });

        await RunTicks(1);

        await Client.WaitAssertion(() =>
        {
            var clientBox = CEntMan.GetComponent<KsMysteryBoxComponent>(clientBoxUid);
            Assert.That(clientBox.ShownRoll, Is.EqualTo(clientBox.Rolls.Count - 1),
                "the shown roll must be clamped to the last networked roll");
        });
    }
}
