using System.Numerics;
using Content.Client._KS14.Weapons.Ranged.AimRecoil;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The turning gun crosshair (<see cref="KsGunSightRenderer"/>).
/// </summary>
public sealed class KsGunSightRendererTest
{
    private static readonly Vector2 Center = new(100f, 50f);

    /// <summary>
    ///     However far the arcs have turned, what is drawn stays out of the lower right, where the held gun's icon is, and
    ///         is the sprite turned by that much and nothing else.
    /// </summary>
    [Test]
    public void ArcsTurnAndTheGapStays([Values(0, 37, 90, 200, 359)] int degrees)
    {
        var spin = Angle.FromDegrees(degrees);
        var vertices = new DrawVertexUV2D[98];
        // A 64 pixel sprite somewhere in a bigger sheet.
        var region = UIBox2.FromDimensions(new Vector2(128f, 192f), new Vector2(64f, 64f));
        KsGunSightRenderer.FillRing(vertices, Center, 40f, 0.3f, 0.5f, KsGunSightRenderer.GapEnd, KsGunSightRenderer.GapStart + Math.Tau, spin, region, new Vector2i(256, 512));

        Assert.Multiple(() =>
        {
            foreach (var vertex in vertices)
            {
                var offset = vertex.Position - Center;
                var clockwise = (new Angle(offset).Degrees + 360) % 360;
                Assert.That(clockwise <= KsGunSightRenderer.GapStart.Degrees + 0.01 || clockwise >= KsGunSightRenderer.GapEnd.Degrees - 0.01,
                    $"something is drawn in the gap, at {clockwise} degrees");

                var pixel = new Vector2(vertex.UV.X * 256f, (1f - vertex.UV.Y) * 512f) - region.TopLeft - new Vector2(32f, 32f);
                var expected = (-spin).RotateVec(offset) / 40f * 64f;
                Assert.That((pixel - expected).Length(), Is.LessThan(0.01f), $"the wrong part of the sprite is shown at {clockwise} degrees");
            }
        });
    }
}
