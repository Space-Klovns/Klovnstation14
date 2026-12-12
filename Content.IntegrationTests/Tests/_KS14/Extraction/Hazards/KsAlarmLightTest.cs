#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Hazards;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     Alarms taking over one light: it shows the look set last, falls back to the one set before when that holder
///         lets go (not to an arbitrary one), and gets its own colour back when the last lets go. Mechanism test on a
///         light made in the test.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAlarmLightSystem))]
public sealed class KsAlarmLightTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly Color OwnColor = Color.White;
    private static readonly KsAlarmLightLook FirstLook = new(Color.Red, 1f);
    private static readonly KsAlarmLightLook SecondLook = new(Color.Blue, 1f);
    private static readonly KsAlarmLightLook ThirdLook = new(Color.Green, 1f);

    [Test]
    public async Task ReleasingTheLastHolderShowsTheOneBefore()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var alarmLightSystem = SEntMan.System<KsAlarmLightSystem>();
            var lightUid = SEntMan.Spawn(null, testMap.MapCoords);
            SEntMan.System<SharedPointLightSystem>().SetColor(lightUid, OwnColor, SEntMan.EnsureComponent<PointLightComponent>(lightUid));

            var firstHolder = SEntMan.Spawn(null, testMap.MapCoords);
            var secondHolder = SEntMan.Spawn(null, testMap.MapCoords);
            var thirdHolder = SEntMan.Spawn(null, testMap.MapCoords);
            Assert.That(alarmLightSystem.Hold(lightUid, firstHolder, FirstLook), Is.True);
            Assert.That(alarmLightSystem.Hold(lightUid, secondHolder, SecondLook), Is.True);
            Assert.That(alarmLightSystem.Hold(lightUid, thirdHolder, ThirdLook), Is.True);
            Assert.That(SComp<PointLightComponent>(lightUid).Color, Is.EqualTo(ThirdLook.Color), "the last holder's look shows");

            alarmLightSystem.Release(lightUid, thirdHolder);
            Assert.That(SComp<PointLightComponent>(lightUid).Color, Is.EqualTo(SecondLook.Color),
                "when the last holder lets go, the one that set its look before it shows");

            alarmLightSystem.Hold(lightUid, firstHolder, FirstLook);
            alarmLightSystem.Release(lightUid, firstHolder);
            Assert.That(SComp<PointLightComponent>(lightUid).Color, Is.EqualTo(SecondLook.Color),
                "a holder letting go that is not the last changes nothing");

            alarmLightSystem.Release(lightUid, secondHolder);
            Assert.That(SComp<PointLightComponent>(lightUid).Color, Is.EqualTo(OwnColor), "the light goes back to its own colour");
            Assert.That(SEntMan.HasComponent<KsAlarmLitComponent>(lightUid), Is.False, "and carries no mark of the alarms");
        });
    }
}
