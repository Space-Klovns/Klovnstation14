#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.GameTicking;
using Content.Server.MapText;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using System.Numerics;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     An extraction rule beside a normal round: the mechanism is placed on the station by hand, before or after the
///         rule, and a body is claimed when it deploys. Mechanism tests, on the test rules, mob and pad; the pooled
///         round's test map stands in for the station.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsExtractionStationModeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _endlessRule = KsRaidTestPrototypes.Ids.EndlessRuleId;
    private readonly EntProtoId _longRule = KsRaidTestPrototypes.Ids.EndlessLongRuleId;
    private readonly EntProtoId _longAltRule = KsRaidTestPrototypes.Ids.EndlessLongAltRuleId;
    private readonly EntProtoId _claimingRule = KsRaidTestPrototypes.Ids.RuleId;
    private readonly EntProtoId _pad = KsRaidTestPrototypes.Ids.PadId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _hatch = "KsTestSellHatch";
    private readonly EntProtoId _board = "KsTestTallyBoard";

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    private const float CapSeconds = 120f;

    private async Task<EntityUid> SpawnPlayerMob(TestMapData map, bool attach)
    {
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, map.GridCoords);
            if (attach)
                Server.PlayerMan.SetAttachedEntity(ServerSession!, mob);

            SEntMan.EventBus.RaiseEvent(EventSource.Local,
                new PlayerSpawnCompleteEvent(mob, ServerSession!, null, lateJoin: true, silent: true, 0, EntityUid.Invalid, new HumanoidCharacterProfile()));
        });

        return mob;
    }

    private async Task<bool> Deploy(EntityUid mob)
    {
        var deployed = false;
        await Server.WaitPost(() => deployed = Server.System<KsRaidDeployPadSystem>().TryDeploy(mob));
        return deployed;
    }

    private KsRaidPadState PadState(EntityUid pad)
    {
        return SEntMan.GetComponent<KsRaidDeployPadComponent>(pad).State;
    }

    [Test]
    public async Task DeployingClaimsTheBodyAndSpawningDoesNot()
    {
        var map = await Pair.CreateTestMap();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        var mob = await SpawnPlayerMob(map, attach: true);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsRaidBodyComponent>(mob), Is.False, "a spawn beside the endless rule should not be claimed"));

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, CapSeconds);
        Assert.That(await Deploy(mob), Is.True, "the mob should deploy");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent(mob, out KsRaidBodyComponent? body), Is.True, "deploying should claim the body");
            Assert.That(body!.UserId, Is.EqualTo(ServerSession!.UserId));

            var ledger = SEntMan.GetComponent<KsRaidLedgerComponent>(ruleUid);
            Assert.That(Server.System<KsRaidScoringSystem>().TryGetEntry((ruleUid, ledger), ServerSession.UserId, out var entry), Is.True, "the player should have a ledger entry");
            Assert.That(entry!.Scrip, Is.EqualTo(ledger.StartingScrip));
            Assert.That(SEntMan.HasComponent<CMVendorUserComponent>(mob), Is.True, "the scrip should be on the body");
        });
    }

    [Test]
    public async Task EveryoneIsClaimedAtSpawnWhenTheRuleSaysSo()
    {
        var map = await Pair.CreateTestMap();
        await KsRaidTestHelpers.StartRule(Pair, _claimingRule);
        var mob = await SpawnPlayerMob(map, attach: false);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsRaidBodyComponent>(mob), Is.True, "a round-mode rule claims every spawn"));
    }

    [Test]
    public async Task PadPlacedBeforeTheRuleFollowsIt()
    {
        var map = await Pair.CreateTestMap();
        EntityUid pad = default;
        await Server.WaitPost(() => pad = SEntMan.SpawnEntity(_pad, map.GridCoords));
        Assert.That(PadState(pad), Is.EqualTo(KsRaidPadState.Offline), "with no rule the pad is offline");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await Pair.RunTicksSync(1);
        Assert.That(PadState(pad), Is.Not.EqualTo(KsRaidPadState.Offline), "the rule starting should wake the pad");

        // Past the last entry, between raids, the repeating rule still has one to come.
        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, CapSeconds);
        for (var tick = 0; tick < capTicks && rule.RaidsCompleted < rule.Raids.Count; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Intermission, CapSeconds);
        Assert.That(rule.RaidsCompleted, Is.GreaterThanOrEqualTo(rule.Raids.Count), "precondition: the list has run out once");
        Assert.That(PadState(pad), Is.EqualTo(KsRaidPadState.Waiting), "a repeating rule's pad waits for the next raid");

        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(ruleUid));
        Assert.That(PadState(pad), Is.EqualTo(KsRaidPadState.Offline), "the rule ending should close the pad");
    }

    [Test]
    public async Task HatchAndBoardFollowTheLedger()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hatch = default, board = default;
        await Server.WaitPost(() =>
        {
            hatch = SEntMan.SpawnEntity(_hatch, map.GridCoords);
            board = SEntMan.SpawnEntity(_board, map.GridCoords);
        });

        Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(hatch).SellRate, Is.Null, "with no rule the hatch is closed");
        Assert.That(SEntMan.GetComponent<MapTextComponent>(board).Text, Is.Null, "with no rule the board shows its empty text");

        var firstRule = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        var firstLedger = SEntMan.GetComponent<KsRaidLedgerComponent>(firstRule);
        Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(hatch).SellRate, Is.EqualTo(firstLedger.SellRate), "the hatch should open at the ledger's rate");

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            body = SEntMan.SpawnEntity(_mob, map.GridCoords);
            Server.System<KsRaidOwnershipSystem>().SetOwner(body, new NetUserId(Guid.NewGuid()));
            var scoring = Server.System<KsRaidScoringSystem>();
            scoring.AddScore((firstRule, firstLedger), (body, SEntMan.GetComponent<KsRaidBodyComponent>(body)), 40);
            scoring.AddScrip((firstRule, firstLedger), (body, SEntMan.GetComponent<KsRaidBodyComponent>(body)), 100);
        });

        Assert.That(SEntMan.GetComponent<MapTextComponent>(board).Text, Is.Not.Null, "the board should show the standings");

        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(firstRule));
        var secondRule = await KsRaidTestHelpers.StartRule(Pair, _longAltRule);
        var secondLedger = SEntMan.GetComponent<KsRaidLedgerComponent>(secondRule);
        Assert.That(secondLedger.SellRate, Is.Not.EqualTo(firstLedger.SellRate), "precondition: the ledgers differ");

        Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(hatch).SellRate, Is.EqualTo(secondLedger.SellRate), "the hatch should read the new rule's ledger");
        Assert.That(SEntMan.GetComponent<MapTextComponent>(board).Text, Is.Null, "the board should read the new rule's empty ledger");
        Assert.That(BodyScrip(body, secondLedger), Is.EqualTo(secondLedger.StartingScrip),
            "the body should carry the new ledger's scrip, which a toll charges, not what it had under the old one");

        string? secondStandings = null;
        await Server.WaitPost(() =>
        {
            var scoring = Server.System<KsRaidScoringSystem>();
            scoring.AddScore((secondRule, secondLedger), (body, SEntMan.GetComponent<KsRaidBodyComponent>(body)), 5);
            scoring.AddScrip((secondRule, secondLedger), (body, SEntMan.GetComponent<KsRaidBodyComponent>(body)), 3);
            secondStandings = SEntMan.GetComponent<MapTextComponent>(board).Text;
        });
        Assert.That(secondStandings, Is.Not.Null, "precondition: the board shows the new rule's standings");

        // The rule that ended last, not the oldest, is the one read once none runs.
        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(secondRule));
        Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(hatch).SellRate, Is.EqualTo(secondLedger.SellRate), "after the new rule ends the hatch should still read its ledger");
        Assert.That(SEntMan.GetComponent<MapTextComponent>(board).Text, Is.EqualTo(secondStandings), "after the new rule ends the board should still show its standings");
        Assert.That(BodyScrip(body, secondLedger), Is.EqualTo(secondLedger.StartingScrip + 3), "after the new rule ends the body should keep its scrip");
    }

    private int? BodyScrip(EntityUid body, KsRaidLedgerComponent ledger)
    {
        var extraPoints = SEntMan.GetComponent<CMVendorUserComponent>(body).ExtraPoints;
        return extraPoints != null && extraPoints.TryGetValue(ledger.PointsType, out var scrip) ? scrip : null;
    }

    [Test]
    public async Task ReturnFallsBackToAPadWhenNoReturnPoint()
    {
        var map = await Pair.CreateTestMap();
        var padCoordinates = map.GridCoords.Offset(new Vector2(2f, 2f));
        var pointCoordinates = map.GridCoords.Offset(new Vector2(-2f, -2f));
        EntityUid pad = default;
        await Server.WaitPost(() => pad = SEntMan.SpawnEntity(_pad, padCoordinates));

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, CapSeconds);
        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        Assert.That(rule.NoReturnAlerts, Is.Zero, "a pad is somewhere to return to, so no alert");

        var mob = await SpawnPlayerMob(map, attach: false);
        Assert.That(await Deploy(mob), Is.True);

        await AssertExtractLandsAt(mob, rule, map, pad, "with no return point the mob should return to the pad");

        // A return point placed mid-raid is used from then on.
        Assert.That(await Deploy(mob), Is.True);
        EntityUid returnPoint = default;
        await Server.WaitPost(() => returnPoint = SEntMan.SpawnEntity(ReturnPointPrototype, pointCoordinates));
        await AssertExtractLandsAt(mob, rule, map, returnPoint, "a return point should win over a pad");
    }

    [Test]
    public async Task NothingToReturnToRefusesAndTellsTheAdmins()
    {
        var map = await Pair.CreateTestMap();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, CapSeconds);
        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        Assert.That(rule.NoReturnAlerts, Is.EqualTo(1), "the raid opened with nowhere to return to, once");

        var mob = await SpawnPlayerMob(map, attach: false);
        Assert.That(await Deploy(mob), Is.True);
        var raidMapUid = rule.RaidMapUid!.Value;

        await Server.WaitAssertion(() =>
        {
            var beacon = SEntMan.GetComponent<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
            Server.System<SharedTransformSystem>().SetCoordinates(mob, SEntMan.GetComponent<TransformComponent>(beacon).Coordinates);
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(mob, beacon), Is.False, "with nowhere to go the extraction should refuse");
            Assert.That(SEntMan.GetComponent<TransformComponent>(mob).MapUid, Is.EqualTo(raidMapUid), "the mob should stay in the raid");
        });
    }

    private async Task AssertExtractLandsAt(EntityUid mob, KsExtractionRuleComponent rule, TestMapData map, EntityUid expected, string message)
    {
        await Server.WaitAssertion(() =>
        {
            var beacon = SEntMan.GetComponent<KsRaidMapComponent>(rule.RaidMapUid!.Value).ExtractionPoints[0];
            var transformSystem = Server.System<SharedTransformSystem>();
            transformSystem.SetCoordinates(mob, SEntMan.GetComponent<TransformComponent>(beacon).Coordinates);
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(mob, beacon), Is.True, "the extraction should go through");

            var position = transformSystem.GetWorldPosition(mob);
            var expectedPosition = transformSystem.GetWorldPosition(expected);
            Assert.That((position - expectedPosition).Length(), Is.LessThan(0.01f), message);
            Assert.That(SEntMan.GetComponent<TransformComponent>(mob).MapUid, Is.EqualTo(map.MapUid));
        });
    }
}
