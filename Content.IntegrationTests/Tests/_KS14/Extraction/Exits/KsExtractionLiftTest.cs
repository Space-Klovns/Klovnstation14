#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The cargo lift: an extraction point that takes no one while it has no power. Mechanism tests, on a test lift
///         (the test beacon with a plain power receiver, switched by hand); the live lift is checked as content, as a
///         bus load that follows its map's bus.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionLiftSystem))]
public sealed class KsExtractionLiftTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidLift
  components:
  - type: ApcPowerReceiver
  - type: KsExtractionLift
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _lift = "KsTestRaidLift";

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    private static readonly EntProtoId LiveLiftPrototype = "KsRaidExtractionLift";

    private const float GenerationCapSeconds = 120f;

    private EntityUid _raidMapUid;
    private EntityUid _homeMapUid;
    private EntityUid _liftUid;
    private EntityUid _mobUid;

    /// <summary>
    ///     An open raid, a lift standing on it, unpowered, and a mob beside it; the return point is on another map.
    /// </summary>
    private async Task SetUpLift()
    {
        var testMap = await Pair.CreateTestMap();
        _homeMapUid = testMap.MapUid;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            _mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints[0];
            var coordinates = SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates;
            _liftUid = SEntMan.SpawnAtPosition(_lift, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(_mobUid, coordinates);
        });

        await Pair.RunTicksSync(2);
    }

    private async Task SetPowered(bool powered)
    {
        await Server.WaitPost(() => Server.System<SharedPowerReceiverSystem>().SetNeedsPower(_liftUid, !powered));
        await Pair.RunTicksSync(2);
    }

    private async Task Activate()
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(_mobUid, _liftUid), Is.True, "the lift should handle the use");
        });
    }

    private async Task RunExtractionDelay(float factor = 2f)
    {
        var seconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(_liftUid).ExtractDelay.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, seconds * factor + 1f));
    }

    private EntityUid? MapOfMob()
    {
        return SEntMan.GetComponent<TransformComponent>(_mobUid).MapUid;
    }

    [Test]
    public async Task UnpoweredLiftRefusesAndPoweredLiftExtracts()
    {
        await SetUpLift();
        Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_liftUid).Live, Is.True, "precondition: the raid is open");

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Empty, "an unpowered lift should lock on to no one");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "an unpowered lift should take no one");
        });

        await SetPowered(true);
        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "a powered lift should take the mob home"));
    }

    [Test]
    public async Task PowerLostWhileLockingOnStopsTheRide()
    {
        await SetUpLift();
        await SetPowered(true);

        await Activate();
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Not.Empty, "precondition: the powered lift locked on"));

        await SetPowered(false);
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a lift whose power went out while it locked on should take no one"));
    }

    [Test]
    public async Task ServerRefusesAnUnpoweredLiftEvenWhenAskedDirectly()
    {
        await SetUpLift();

        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(_mobUid, _liftUid), Is.False, "the server's own check should refuse an unpowered lift");
        });
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid)));
    }

    [Test]
    public async Task ExamineSaysWhatTheLiftWaitsFor()
    {
        await SetUpLift();
        var reason = Server.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-lift-no-power");

        await Server.WaitAssertion(() =>
        {
            var examineSystem = Server.System<ExamineSystemShared>();
            Assert.That(examineSystem.GetExamineText(_liftUid, _mobUid).ToMarkup(), Does.Contain(reason), "an unpowered lift should say what it waits for");
        });

        await SetPowered(true);
        await Server.WaitAssertion(() =>
        {
            var examineSystem = Server.System<ExamineSystemShared>();
            Assert.That(examineSystem.GetExamineText(_liftUid, _mobUid).ToMarkup(), Does.Not.Contain(reason), "a powered lift waits for nothing");
        });
    }

    /// <summary>
    ///     The live lift is a load of its map's bus: on a map nothing feeds, it has no power, and says so.
    /// </summary>
    [Test]
    public async Task TheLiveLiftFollowsTheBusAndRefusesWithoutPower()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid liftUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            liftUid = SEntMan.SpawnAtPosition(LiveLiftPrototype, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(_mob, testMap.GridCoords);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<Content.Shared._KS14.Power.Bus.KsPowerBusLoadComponent>(liftUid), Is.True, "the lift should be a load of the power bus");
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(liftUid, mobUid, out var answer), Is.False, "a lift on a map with no bus has no power");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo("ks-extraction-lift-no-power"));
        });
    }
}
