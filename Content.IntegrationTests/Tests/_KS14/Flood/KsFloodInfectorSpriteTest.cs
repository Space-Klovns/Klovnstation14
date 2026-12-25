#nullable enable
using System.Linq;
using Content.Client.Atmos.EntitySystems;
using Content.Client.DamageState;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Prototypes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The infector is shot where it is seen, so its sac is drawn on its hitbox. The art fills only part of its frame.
/// </summary>
public sealed class KsFloodInfectorSpriteTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private static readonly EntProtoId Infector = "KsFloodInfector";

    [Test]
    public async Task TheSacIsDrawnOnItsHitbox()
    {
        var map = await Pair.CreateTestMap();
        var serverUid = EntityUid.Invalid;
        await Server.WaitPost(() => serverUid = SSpawnAtPosition(Infector, map.GridCoords));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var uid = CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid));
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
            Assert.That(spriteSystem.TryGetLayer((uid, sprite), DamageStateVisualLayers.Base, out var layer, false));
            Assert.That(spriteSystem.TryGetLayer((uid, sprite), FireVisualLayers.Fire, out var fireLayer, false));

            using var stream = Client.ResolveDependency<IResourceManager>()
                .ContentFileRead($"{layer!.ActualRsi!.Path}/{layer.State.Name}.png");
            using var image = Image.Load<Rgba32>(stream);

            // The rows that any of its frames paints, counted from the top of a frame.
            var frame = layer.ActualRsi.Size.Y;
            var rows = Enumerable.Range(0, image.Height)
                .Where(y => Enumerable.Range(0, image.Width).Any(x => image[x, y].A > 0))
                .Select(y => y % frame)
                .ToList();
            var aboveCentre = (frame / 2f - (rows.Min() + rows.Max() + 1) / 2f) / EyeManager.PixelsPerMeter;

            var shape = (PhysShapeCircle)CEntMan.GetComponent<FixturesComponent>(uid).Fixtures["fix1"].Shape;
            var drawn = sprite.Offset.Y + sprite.Scale.Y * (layer.Offset.Y + layer.Scale.Y * aboveCentre);
            Assert.That(drawn, Is.EqualTo(shape.Position.Y).Within(shape.Radius / 4f),
                "the sac is drawn off its hitbox");
            Assert.That(fireLayer!.Offset, Is.EqualTo(layer.Offset), "its flames are drawn off the sac");
        });
    }
}
