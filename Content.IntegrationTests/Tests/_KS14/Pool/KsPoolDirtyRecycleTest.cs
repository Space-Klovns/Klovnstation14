namespace Content.IntegrationTests.Tests._KS14.Pool;

/// <summary>
///     A test that asks for a dirty pair must not be handed an unflushed one from a non-dirty test.
/// </summary>
[TestFixture]
[TestOf(typeof(PoolSettings))]
public sealed class KsPoolDirtyRecycleTest
{
    [Test]
    public void IncomingDirtyTestIsNotFastRecycled()
    {
        var previous = new PoolSettings { Connected = true };
        var incoming = new PoolSettings { Connected = true, Dirty = true };

        Assert.That(previous.CanFastRecycle(incoming), Is.False,
            "a dirty test must not inherit an unflushed pair from a non-dirty test");
        Assert.That(previous.CanFastRecycle(new PoolSettings { Connected = true }), Is.True,
            "a non-dirty test can still reuse the pair without recycling");
    }
}
