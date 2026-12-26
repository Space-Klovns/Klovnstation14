using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Which way the exfil panel's arrows point, and which exit it marks as the nearest. Rules only, no controls.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilGuidance))]
public sealed class KsRaidExfilGuidanceTest
{
    private static readonly Vector2 Viewer = new(10f, -4f);

    /// <summary>
    ///     The arrow agrees with where the eye's own matrix, which the world is drawn with, puts the exit.
    /// </summary>
    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(-37f)]
    public void ArrowPointsWhereTheExitIsOnTheScreen(float eyeDegrees)
    {
        var rotation = Angle.FromDegrees(eyeDegrees);
        var exit = Viewer + new Vector2(7f, 3f);
        var eye = new Eye { Position = new MapCoordinates(Viewer, new MapId(1)), Rotation = rotation };
        eye.GetViewMatrix(out var viewMatrix, Vector2.One);
        var expected = Vector2.Transform(exit, viewMatrix).ToAngle();

        var direction = KsRaidExfilGuidance.GetScreenDirection(Viewer, exit, rotation);

        Assert.That(direction, Is.Not.Null);
        Assert.That(Angle.ShortestDistance(direction!.Value, expected).Degrees, Is.EqualTo(0).Within(0.1), $"{direction.Value.Degrees} against {expected.Degrees}");
    }

    [Test]
    public void NoArrowAtTheExit()
    {
        Assert.That(KsRaidExfilGuidance.GetScreenDirection(Viewer, Viewer, Angle.Zero), Is.Null);
    }

    [Test]
    public void NearestIsTheClosestOneTheyCanUse()
    {
        KsRaidExfilRow Row(KsRaidExfilStatus status, float? distance)
            => new("01", "exit", "status", status, distance is { } away ? Viewer + new Vector2(away, 0f) : null);

        Assert.Multiple(() =>
        {
            Assert.That(KsRaidExfilGuidance.GetNearestUsable(
                [
                    Row(KsRaidExfilStatus.Unknown, null),
                    Row(KsRaidExfilStatus.Closed, 2f),
                    Row(KsRaidExfilStatus.Available, 30f),
                    Row(KsRaidExfilStatus.Conditional, 4f),
                    Row(KsRaidExfilStatus.Ready, 20f),
                ],
                Viewer), Is.EqualTo(4), "nearer ones that would turn them away don't count, one whose condition is met does");
            Assert.That(KsRaidExfilGuidance.GetNearestUsable([Row(KsRaidExfilStatus.Unknown, null), Row(KsRaidExfilStatus.Closed, 2f)], Viewer),
                Is.Null, "none usable, none marked");
        });
    }
}
