#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._RMC14.Vendors;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The toll gate: an extraction point that takes scrip from the contractor it lets through. Mechanism tests, on a test
///         gate (the test beacon with a price) and a rule with a ledger of its own; the live gate is checked as content.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedExtractionTollSystem))]
public sealed class KsExtractionTollTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidTollGate
  components:
  - type: KsExtractionToll
    price: 20

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRuleToll
  components:
  - type: KsRaidLedger
    startingScrip: 30
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleToll";
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _gate = "KsTestRaidTollGate";

    private readonly EntProtoId LiveGatePrototype = "KsRaidExtractionTollGate";

    private const float GenerationCapSeconds = 120f;

    private readonly NetUserId _userId = new(Guid.NewGuid());

    private EntityUid _ruleUid;
    private EntityUid _raidMapUid;
    private EntityUid _homeMapUid;
    private EntityUid _gateUid;
    private EntityUid _mobUid;

    /// <summary>
    ///     An open raid with a ledger, a gate standing on it, and a mob beside it; the return point is on another map.
    /// </summary>
    /// <param name="contractor">
    ///     Whether the mob is a contractor, a player's body for the raid.
    /// </param>
    private async Task SetUpGate(bool contractor = true)
    {
        var testMap = await Pair.CreateTestMap();
        _homeMapUid = testMap.MapUid;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.ReturnPointPrototype, testMap.GridCoords);
            _mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints[0];
            var coordinates = SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates;
            _gateUid = SEntMan.SpawnAtPosition(_gate, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(_mobUid, coordinates);

            if (contractor)
                Server.System<KsRaidOwnershipSystem>().SetOwner(_mobUid, _userId);
        });

        await Pair.RunTicksSync(2);
    }

    private int Price()
    {
        return SEntMan.GetComponent<KsExtractionTollComponent>(_gateUid).Price;
    }

    /// <summary>
    ///     Moves the contractor's scrip, in the ledger and on the body, to the amount.
    /// </summary>
    private async Task SetScrip(int scrip)
    {
        await Server.WaitPost(() =>
        {
            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            scoring.AddScrip(ledger, (_mobUid, SEntMan.GetComponent<KsRaidBodyComponent>(_mobUid)), scrip - GetLedgerScrip());
        });
    }

    private int GetLedgerScrip()
    {
        var scoring = Server.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, _userId, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }

    private int GetMirroredScrip()
    {
        var ledgerPointsType = Server.System<KsRaidScoringSystem>().TryGetLedger(out var ledger) ? ledger.Comp.PointsType : "";
        return SEntMan.GetComponent<CMVendorUserComponent>(_mobUid).ExtraPoints![ledgerPointsType];
    }

    private async Task Activate()
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(_mobUid, _gateUid), Is.True, "the gate should handle the use");
        });
    }

    private async Task RunExtractionDelay(float factor = 2f)
    {
        var seconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(_gateUid).ExtractDelay.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, seconds * factor + 1f));
    }

    private EntityUid? MapOfMob()
    {
        return SEntMan.GetComponent<TransformComponent>(_mobUid).MapUid;
    }

    /// <summary>
    ///     A gate says what it costs, and takes no one who is a point short of it, asked directly or used.
    /// </summary>
    [Test]
    public async Task ShortOfScripRefuses()
    {
        await SetUpGate();
        var priceLine = Server.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-toll-examine", ("price", Price()));
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<ExamineSystemShared>().GetExamineText(_gateUid, _mobUid).ToMarkup(), Does.Contain(priceLine), "a gate should say what it costs"));

        await SetScrip(Price() - 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(_mobUid, _gateUid), Is.False, "the server's own check should refuse a contractor short of scrip");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a gate asked directly should take no one who can't pay");
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Empty, "a gate should lock on to no one who can't pay");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a gate should take no one who can't pay");
            Assert.That(GetLedgerScrip(), Is.EqualTo(Price() - 1), "a refused contractor should not be charged");
            Assert.That(GetMirroredScrip(), Is.EqualTo(Price() - 1), "a refused contractor's balance should stay");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).Extractions, Is.Zero, "a refused run should not count");
        });
    }

    /// <summary>
    ///     A ride cancelled while the gate locks on costs nothing; the one that goes through is charged once.
    /// </summary>
    [Test]
    public async Task CancelledRideIsFreeAndPaidRideChargesOnce()
    {
        await SetUpGate();
        var before = GetLedgerScrip();
        Assert.That(before, Is.GreaterThanOrEqualTo(Price()), "precondition: the contractor can pay");

        await Activate();
        await Server.WaitAssertion(() =>
        {
            var doAfterComponent = SEntMan.GetComponent<DoAfterComponent>(_mobUid);
            Assert.That(doAfterComponent.DoAfters, Is.Not.Empty, "precondition: the gate locked on");
            foreach (var id in doAfterComponent.DoAfters.Keys)
            {
                Server.System<SharedDoAfterSystem>().Cancel(_mobUid, id);
            }
        });

        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a cancelled ride should take no one");
            Assert.That(GetLedgerScrip(), Is.EqualTo(before), "a ride that did not happen should cost nothing");
            Assert.That(GetMirroredScrip(), Is.EqualTo(before), "a ride that did not happen should leave the body's balance");
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "a gate should take a contractor who can pay");
            Assert.That(GetLedgerScrip(), Is.EqualTo(before - Price()), "the ride should be charged once to the ledger");
            Assert.That(GetMirroredScrip(), Is.EqualTo(before - Price()), "the charge should reach the body's balance");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).Extractions, Is.EqualTo(1), "the paid run should count once");
        });
    }

    [Test]
    public async Task NonContractorRefused()
    {
        await SetUpGate(contractor: false);

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Empty, "a gate should lock on to no one with no scrip");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a gate should take no one who is not a contractor");
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_gateUid, _mobUid, out var answer), Is.False);
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(SEntMan.GetComponent<KsExtractionTollComponent>(_gateUid).NotContractorMessage.Id));
        });
    }

    /// <summary>
    ///     The live gate follows the ledger's scrip key, and is shut where there is no ledger.
    /// </summary>
    [Test]
    public async Task TheLiveGateTakesTheLedgersKeyAndIsShutWithoutOne()
    {
        if (!SProtoMan.HasIndex(LiveGatePrototype))
            Assert.Ignore($"{LiveGatePrototype} is module data and the module is not here.");

        var testMap = await Pair.CreateTestMap();
        EntityUid gateUid = default;
        await Server.WaitPost(() => gateUid = SEntMan.SpawnAtPosition(LiveGatePrototype, testMap.GridCoords));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsExtractionTollComponent>(gateUid).PointsType, Is.Null, "no ledger, no key"));

        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsRaidScoringSystem>().TryGetLedger(out var ledger));
            Assert.That(SEntMan.GetComponent<KsExtractionTollComponent>(gateUid).PointsType, Is.EqualTo(ledger.Comp.PointsType));
        });
    }
}
