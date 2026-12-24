using Content.Client._KS14.Mirror;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Graphics;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

/// <summary>
///     The shaders the overlay makes for each strength of reflector keep to the reflectors of that strength. Without the
///         stencil, reflections show beside puddles too, and add up over every strength in view.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMirrorOverlay))]
public sealed class KsMirrorShaderTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task ShadersOfEachStrengthTestTheStencil()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            Assert.That(Pair.Client.Resolve<IOverlayManager>().TryGetOverlay<KsMirrorOverlay>(out var overlay), "no overlay");

            const int level = 4;
            const int reference = level << KsMirrorOverlay.LevelShift;
            var (mask, opaque, translucent) = overlay!.GetLevelShaders(level);

            Assert.Multiple(() =>
            {
                foreach (var shader in new[] { mask, opaque, translucent })
                {
                    Assert.That(shader.Stencil.Enabled, "the stencil is off");
                    Assert.That(shader.Stencil.Ref, Is.EqualTo(reference));
                    Assert.That(shader.Stencil.WriteMask & (1 << KsMirrorOverlay.LevelShift) - 1, Is.Zero, "writes others' bits");
                }

                Assert.That(mask.Stencil.Op, Is.EqualTo(StencilOp.Replace));
                Assert.That(opaque.Stencil.Func, Is.EqualTo(StencilFunc.Equal));
                Assert.That(opaque.Stencil.Op, Is.EqualTo(StencilOp.Zero), "solid pixels have to be drawn only once");
                Assert.That(translucent.Stencil.Func, Is.EqualTo(StencilFunc.Equal));
            });
        });
    }
}
