#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Throwing;

/// <summary>
///     A client that predicts the same slam again soon after says it only once, for each thrown entity by itself.
/// </summary>
[TestFixture]
[TestOf(typeof(KsThrownSlamSystem))]
public sealed class KsSlamAnnouncementTest : GameTest
{
    [Test]
    public async Task ARepeatedSlamIsNotAnnounced()
    {
        var testMap = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var thrownSlamSystem = CEntMan.System<KsThrownSlamSystem>();
            var firstUid = CEntMan.SpawnEntity(null, new MapCoordinates(default, testMap.MapId));
            var secondUid = CEntMan.SpawnEntity(null, new MapCoordinates(default, testMap.MapId));

            Assert.That(thrownSlamSystem.ShouldAnnounce(firstUid), Is.True);
            Assert.That(thrownSlamSystem.ShouldAnnounce(firstUid), Is.False, "said already");
            Assert.That(thrownSlamSystem.ShouldAnnounce(secondUid), Is.True, "another entity's slam is its own");
        });
    }
}
