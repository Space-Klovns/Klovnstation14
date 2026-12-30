using Content.Client.Materials;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     When the client lets go of the amount it shows for material just put in. See <see cref="KsLatheMaterialTest"/> for the
///         rest of it.
/// </summary>
[TestOf(typeof(MaterialStorageSystem))]
public sealed class KsMaterialHoldTest
{
    /// <summary>
    ///     Measured in a real client with latency, where a frame runs between the insert and the next state; the headless client
    ///         here can't reproduce that ordering, so the decision is checked on its own.
    /// </summary>
    [Test]
    public void TheHoldWaitsForTheServerToReachTheInsert()
    {
        var inserted = new GameTick(100);
        var before = new GameTick(99);

        Assert.That(MaterialStorageSystem.KsCanRelease(before, inserted, stored: 500, held: 500), Is.False,
            "The client's own prediction already shows the insert, so it can't be what releases the hold.");
        Assert.That(MaterialStorageSystem.KsCanRelease(inserted, inserted, stored: 500, held: 500), Is.True,
            "The server has reached the insert and has the amount.");
        Assert.That(MaterialStorageSystem.KsCanRelease(inserted, inserted, stored: 0, held: 500), Is.False,
            "The server's amount doesn't have the insert yet.");
    }
}
