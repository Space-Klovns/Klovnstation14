#nullable enable
using System.Linq;
using Content.Client._KS14.Graphics;
using Content.Client._KS14.MysteryBox;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.MysteryBox;
using Content.Client.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MysteryBox;

/// <summary>
///     The mystery box's client visuals: the prize prop (a client-side entity over the box) rises while the box is
///         open, shows every layer of the rolled prize, draws over the box's rays, is outlined while claimable, and goes
///         once the box closes. A headless client still runs <c>FrameUpdate</c>, so the sprite state is real.
/// </summary>
[TestOf(typeof(KsMysteryBoxSystem))]
public sealed class KsMysteryBoxVisualsTest : InteractionTest
{
    // The prize has a magazine-charge layer that its visualizer hides at init and shows once appearance data
    // (or the lack of it) is applied: the layer a single prototype-icon texture used to drop.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMysteryVisualPrize
  components:
  - type: Item
  - type: Appearance
  - type: Sprite
    sprite: Objects/Weapons/Guns/Battery/advancedlasergun.rsi
    layers:
    - state: base
      map: [ enum.GunVisualLayers.Base ]
    - state: mag-unshaded-4
      map: [ enum.GunVisualLayers.MagUnshaded ]
      shader: unshaded
  - type: MagazineVisuals
    magState: mag
    steps: 5
    zeroVisible: false

- type: entity
  id: KsTestMysteryVisualBox
  parent: KsBaseMysteryBox
  components:
  - type: KsMysteryBox
    initialDisplay: KsTestMysteryVisualPrize
    prizes:
    - KsTestMysteryVisualPrize
";

    private readonly EntProtoId _box = "KsTestMysteryVisualBox";

    [Test]
    public async Task PrizePropRisesWhileOpenAndGoesOnceClosed()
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

        EntityUid prop = default;
        await Client.WaitAssertion(() =>
        {
            var clientComponent = CEntMan.GetComponent<KsMysteryBoxComponent>(clientBox);
            Assert.That(clientComponent.PrizeProp, Is.Not.Null, "the box should show a prize prop while open");
            prop = clientComponent.PrizeProp!.Value;
            var propSprite = CEntMan.GetComponent<SpriteComponent>(prop);
            Assert.That(propSprite.Visible, Is.True, "the prize prop should be visible while the box is open");
            Assert.That(propSprite.Scale.X, Is.GreaterThan(startScale).And.LessThan(1f));
            Assert.That(propSprite.Offset.Y, Is.GreaterThan(startOffset).And.LessThan(endOffset));
        });

        // Once the offer expires and the box closes, the prop is gone.
        var total = box.ChooseDuration + box.PresentDuration + box.ExpireDuration;
        await RunSeconds((float)(total.TotalSeconds + 0.1));

        await Client.WaitAssertion(() =>
        {
            var clientComponent = CEntMan.GetComponent<KsMysteryBoxComponent>(clientBox);
            Assert.That(clientComponent.PrizeProp, Is.Null, "the box should drop its prize prop once closed");
            Assert.That(CEntMan.Deleted(prop) || CEntMan.IsQueuedForDeletion(prop), Is.True,
                "the prize prop should be deleted once the box closes");
        });
    }

    [Test]
    public async Task PrizePropShowsEveryLayerOverTheRaysAndIsOutlinedWhenClaimable()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();
        var clientBox = ToClient(Target!.Value);

        await Interact();

        // Past choosing, the prize is presented and claimable.
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + box.PresentDuration.TotalSeconds / 2));

        await Client.WaitAssertion(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var clientComponent = CEntMan.GetComponent<KsMysteryBoxComponent>(clientBox);
            Assert.That(clientComponent.PrizeProp, Is.Not.Null);
            var prop = clientComponent.PrizeProp!.Value;
            var propSprite = CEntMan.GetComponent<SpriteComponent>(prop);
            var boxSprite = CEntMan.GetComponent<SpriteComponent>(clientBox);

            // Every layer of the prize, the visualizer-driven one shown as it would be on the floor.
            Assert.That(propSprite.AllLayers.Count(), Is.EqualTo(2), "the prop should copy every layer of the prize");
            Assert.That(spriteSystem.LayerMapTryGet((prop, propSprite), GunVisualLayers.MagUnshaded, out var magLayer, false), Is.True);
            Assert.That(propSprite[magLayer].Visible, Is.True, "the prize's charge layer should be shown");

            // The rays are a layer of the box; the prop must draw after the whole box.
            Assert.That(propSprite.DrawDepth, Is.EqualTo(boxSprite.DrawDepth));
            Assert.That(propSprite.RenderOrder, Is.GreaterThan(boxSprite.RenderOrder),
                "the prize must draw over the box's rays, not under them");

            // The outline samples the prop's own render target, never the texture atlas around a layer's frame.
            Assert.That(spriteSystem.HasPostShader((prop, propSprite), KsPostShaderIds.MysteryBoxPrizeOutline), Is.True,
                "a claimable prize should carry the outline post-shader");
            foreach (var layer in boxSprite.AllLayers)
                Assert.That(((SpriteComponent.Layer)layer).Shader, Is.Null, "no box layer should carry a shader");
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
