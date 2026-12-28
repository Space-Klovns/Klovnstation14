#nullable enable
using Content.Client._KS14.Trail;
using Content.Shared._KS14.Trail;

namespace Content.IntegrationTests.Tests._KS14.Graphics;

/// <summary>
///     A trail is culled by how far it can draw, which has to take in all its tiles: its own position is only where it
///         starts.
/// </summary>
[TestFixture]
[TestOf(typeof(KsTrailOverlay))]
public sealed class KsTrailCullingTest
{
    [Test]
    public void TheReachTakesInTheLastTile()
    {
        var trailComponent = new KsTrailComponent();
        trailComponent.Length = 10;
        trailComponent.Spacing = 2f;

        Assert.That(KsTrailOverlay.GetReach(trailComponent, tileSize: 1f), Is.GreaterThanOrEqualTo(21f));
    }
}
