#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.SpawnReturn;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.SpawnReturn;

/// <summary>
///     Using up the arrivals coupon can make a latejoiner an antag, but not someone who was only returned.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpawnReturnSystem))]
public sealed class KsSpawnReturnAntagTest : KsSpawnReturnTestBase
{
    private const string RulePrototype = "KsSpawnReturnTestAntagRule";

    /// <summary>
    ///     The roll is a coin toss, so this many tries without one won't happen by chance.
    /// </summary>
    private const int Tries = 40;

    [TestPrototypes]
    private const string AntagPrototypes = $@"
- type: antagSpecifier
  id: KsSpawnReturnTestAntag
  prefRoles: [ Traitor ]

- type: entity
  parent: BaseGameRule
  id: {RulePrototype}
  components:
  - type: AntagSelection
    lateJoinAdditional: true
    antags:
    - !type:LinearAntagCount
      proto: KsSpawnReturnTestAntag
      range:
        min: 1
        max: 1
";

    private async Task<EntityUid> SetUpPlayerAndRule()
    {
        await SetUpRound();
        var bodyUid = await SpawnPlayerBody();

        // Before the player asks to be an antag, so that starting the rule doesn't pick them.
        await Server.WaitPost(() => Server.System<GameTicker>().StartGameRule(RulePrototype));
        await Pair.RunTicksSync(5);
        await Pair.SetAntagPreference("Traitor", true);

        await Server.WaitAssertion(() => Assert.That(IsAntag(), Is.False, "precondition"));
        return bodyUid;
    }

    private bool IsAntag()
    {
        return SEntMan.AllEntities<AntagSelectionComponent>()
            .Where(rule => SEntMan.GetComponent<MetaDataComponent>(rule).EntityPrototype?.ID == RulePrototype)
            .Single()
            .Comp.AssignedMinds.Values.Any(minds => minds.Count > 0);
    }

    /// <summary>
    ///     The shuttle leaving the station, which takes up the coupon of whoever has got off. Call on the server thread.
    /// </summary>
    private void LeaveTheStation()
    {
        var ev = new FTLStartedEvent(ShuttleUid, default(EntityCoordinates), StationMapUid, Matrix3x2.Identity, Angle.Zero);
        SEntMan.EventBus.RaiseLocalEvent(ShuttleUid, ref ev);
    }

    [Test]
    public async Task AReturnerGetsNoAntagRoll()
    {
        var bodyUid = await SetUpPlayerAndRule();

        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < Tries; i++)
            {
                Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
                LeaveTheStation();
                Assert.That(IsAntag(), Is.False, $"a returner became an antag, on try {i}");
            }

            // Control: the same player, with a latejoiner's coupon.
            for (var i = 0; i < Tries && !IsAntag(); i++)
            {
                Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
                SEntMan.RemoveComponent<PendingClockInComponent>(bodyUid);
                SEntMan.AddComponent<PendingClockInComponent>(bodyUid);
                LeaveTheStation();
            }

            Assert.That(IsAntag(), "a latejoiner in the same place never became one");
        });
    }

    [Test]
    public async Task ACouponAlreadyHeldStillRolls()
    {
        var bodyUid = await SetUpPlayerAndRule();

        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < Tries && !IsAntag(); i++)
            {
                SEntMan.RemoveComponent<PendingClockInComponent>(bodyUid);
                SEntMan.AddComponent<PendingClockInComponent>(bodyUid);

                Assert.That(Return(bodyUid), Is.EqualTo(KsSpawnReturnDestination.Arrivals));
                LeaveTheStation();
            }

            Assert.That(IsAntag(), "a coupon held before the return lost its roll");
        });
    }
}
