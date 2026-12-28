#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.BatteryShielding;
using Content.Shared._KS14.Sprite;
using Content.Shared._KS14.Trail;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Timing;

/// <summary>
///     Unpausing moves every time a component holds on by how long the pause was, and one that isn't set has to stay unset.
/// </summary>
[TestFixture]
public sealed class KsUnsetTimePauseTest : GameTest
{
    private readonly EntProtoId _entity = "KsUnsetTimePauseTestEntity";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsUnsetTimePauseTestEntity
  components:
  - type: KsSpriteFadeOut
  - type: KsTrailFade
  - type: BatteryShielding
  - type: BtfoingBatteryShielding
    btfoTime: 0
";

    [Test]
    public async Task TimesThatAreNotSetSurviveAPause()
    {
        var map = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(_entity, map.GridCoords));
        await Pair.RunTicksSync(5);

        var metaDataSystem = SEntMan.System<MetaDataSystem>();
        await Server.WaitPost(() => metaDataSystem.SetEntityPaused(uid, true));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.DoesNotThrow(() => metaDataSystem.SetEntityPaused(uid, false));
            Assert.That(SEntMan.GetComponent<KsSpriteFadeOutComponent>(uid).FadeStartTime, Is.Null);
            Assert.That(SEntMan.GetComponent<KsTrailFadeComponent>(uid).StartTime, Is.Null);
            Assert.That(SEntMan.GetComponent<BtfoingBatteryShieldingComponent>(uid).BtfoTime, Is.Null, "the battery is to blow again");
        });
    }
}
