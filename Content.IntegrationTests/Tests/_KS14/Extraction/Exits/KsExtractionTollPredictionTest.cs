#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._RMC14.Vendors;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The toll gate as a connected player's client sees it: the contractor's balance and the gate's price are networked,
///         so a use by one who can't pay is refused there at once, with the gate's line shown once (the server's copy is
///         matched to it), and a use by one who can pay starts its do-after before the server hears of it. Mechanism
///         test, on the test gate.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsExtractionTollSystem))]
public sealed class KsExtractionTollPredictionTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidTollGatePredicted
  components:
  - type: KsExtractionToll
    price: 20

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRuleTollPredicted
  components:
  - type: KsRaidLedger
    startingScrip: 30
";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleTollPredicted";
    private readonly EntProtoId _gate = "KsTestRaidTollGatePredicted";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    private const float GenerationCapSeconds = 120f;
    private const int ClientOnlyTicks = 3;
    private const int WatchTicks = 20;

    [Test]
    public async Task ClientPredictsTheRefusalOnceAndTheStart()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default, gateUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        int price = 0;
        await Server.WaitPost(() =>
        {
            var beaconUid = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
            var coordinates = SComp<TransformComponent>(beaconUid).Coordinates;
            gateUid = SEntMan.SpawnAtPosition(_gate, coordinates);
            price = SComp<KsExtractionTollComponent>(gateUid).Price;
            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, coordinates);

            // A contractor, short of scrip: the ledger gives the starting scrip, so take all but a coin of it.
            Server.System<KsRaidOwnershipSystem>().SetOwner(mobUid, Pair.Player!.UserId);
            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            scoring.AddScrip(ledger, (mobUid, SComp<KsRaidBodyComponent>(mobUid)), -ledger.Comp.StartingScrip + price - 1);
        });
        await Pair.RunTicksSync(10);

        var refusal = "";
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsExtractionPointComponent>(ToClientUid(gateUid)).Live, Is.True, "precondition: the client knows the raid is open");
            Assert.That(CComp<KsExtractionTollComponent>(ToClientUid(gateUid)).PointsType, Is.Not.Null, "precondition: the client knows the gate's key");
            refusal = Client.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-toll-insufficient", ("price", price), ("balance", price - 1));
        });

        // Short of scrip: refused on the client before the server ticks, and shown once in all.
        await ClientActivate(gateUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            // Says what the client saw, for the next failure.
            if (CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)))
                Assert.Fail($"the client should start nothing at a gate it can't pay; it saw {DescribeClientState(mobUid, gateUid)}");
            Assert.That(PopupCount(refusal), Is.EqualTo(1), "the client should show the gate's refusal at once");
        });

        var seen = new HashSet<PopupSystem.WorldPopupLabel>();
        for (var tick = 0; tick < WatchTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => seen.UnionWith(CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text == refusal)));
        }

        Assert.That(seen, Has.Count.EqualTo(1), "the server's copy of the refusal should be matched to the predicted one, not shown again");

        // Able to pay: the client starts the do-after before the server hears of the click.
        await Server.WaitPost(() =>
        {
            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            scoring.AddScrip(ledger, (mobUid, SComp<KsRaidBodyComponent>(mobUid)), price);
        });
        await Pair.RunTicksSync(5);
        await ClientActivate(gateUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() => Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.True, "the client should predict a gate it can pay locking on"));
    }

    private string DescribeClientState(EntityUid mobUid, EntityUid gateUid)
    {
        var clientMobUid = ToClientUid(mobUid);
        var points = CEntMan.TryGetComponent(clientMobUid, out CMVendorUserComponent? vendorUser) && vendorUser.ExtraPoints != null
            ? string.Join(", ", vendorUser.ExtraPoints.Select(pair => $"{pair.Key}={pair.Value}"))
            : "none";
        return $"body={CEntMan.HasComponent<KsRaidBodyComponent>(clientMobUid)}, key={CComp<KsExtractionTollComponent>(ToClientUid(gateUid)).PointsType}, " +
               $"price={CComp<KsExtractionTollComponent>(ToClientUid(gateUid)).Price}, points [{points}], " +
               $"popups [{string.Join(" | ", CEntMan.System<PopupSystem>().WorldLabels.Select(label => label.Text))}]";
    }

    private int PopupCount(string text)
    {
        return CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text == text);
    }

    private async Task ClientActivate(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SComp<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
