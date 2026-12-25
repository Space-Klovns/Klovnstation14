using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Ghost;
using Content.Shared.Ghost;
using Content.Shared.Light.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Ghost;

[TestOf(typeof(KsBooPerformerSystem))]
public sealed class KsBooPerformerTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestBooPerformer
  components:
  - type: KsBooPerformer
";

    [Test]
    public async Task BooFlickersALight()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var performerUid = SEntMan.SpawnEntity("KsTestBooPerformer", testMap.GridCoords);
            var lightUid = SEntMan.SpawnEntity("Poweredlight", testMap.GridCoords);

            var booEvent = new BooActionEvent { Performer = performerUid };
            SEntMan.EventBus.RaiseLocalEvent(performerUid, booEvent);

            Assert.Multiple(() =>
            {
                Assert.That(booEvent.Handled, Is.True, "nothing handled the boo");
                Assert.That(SEntMan.HasComponent<BlinkingPoweredLightComponent>(lightUid), Is.True, "the light didn't flicker");
            });
        });
    }
}
