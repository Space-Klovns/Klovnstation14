#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using Content.Shared.Power.EntitySystems;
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
///     The bay as a connected player's client sees it: the bay's power is networked, so a use of an unpowered bay is
///         refused there at once, with the bay's line shown once (the server's copy is matched to it), and a use of a
///         powered one starts its do-after before the server hears of it. Mechanism test, on the test bay.
/// </summary>
[TestFixture]
[TestOf(typeof(KsEscapePodBaySystem))]
public sealed class KsEscapePodBayPredictionTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidPodBayPredicted
  components:
  - type: ApcPowerReceiver
  - type: KsEscapePodBay
";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _podBay = "KsTestRaidPodBayPredicted";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Client ticks run after a click while the server stands still.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    /// <summary>
    ///     Ticks to watch for the server's copy of a popup.
    /// </summary>
    private const int WatchTicks = 20;

    [Test]
    public async Task ClientPredictsTheRefusalOnceAndTheStart()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default, podBayUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnAtPosition(ReturnPointPrototype, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
            var coordinates = SComp<TransformComponent>(beaconUid).Coordinates;
            podBayUid = SEntMan.SpawnAtPosition(_podBay, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, coordinates);
        });
        await Pair.RunTicksSync(10);

        var refusal = Client.ResolveDependency<ILocalizationManager>().GetString(SComp<KsEscapePodBayComponent>(podBayUid).NoPowerMessage);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsExtractionPointComponent>(ToClientUid(podBayUid)).Live, Is.True, "precondition: the client knows the raid is open");
            Assert.That(CEntMan.System<SharedPowerReceiverSystem>().IsPowered(ToClientUid(podBayUid)), Is.False, "precondition: the client sees the bay unpowered");
        });

        // Unpowered: refused on the client before the server ticks, and shown once in all.
        await ClientActivate(podBayUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.False, "the client should start nothing at an unpowered bay");
            Assert.That(PopupCount(refusal), Is.EqualTo(1), "the client should show the bay's refusal at once");
        });

        var seen = new HashSet<PopupSystem.WorldPopupLabel>();
        for (var tick = 0; tick < WatchTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => seen.UnionWith(CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text == refusal)));
        }

        Assert.That(seen, Has.Count.EqualTo(1), "the server's copy of the refusal should be matched to the predicted one, not shown again");

        // Powered: the client starts the do-after before the server hears of the click.
        await Server.WaitPost(() => Server.System<SharedPowerReceiverSystem>().SetNeedsPower(podBayUid, false));
        await Pair.RunTicksSync(5);
        await ClientActivate(podBayUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            // Seen failing about 1 run in 3 elsewhere, never here: says what the client saw, for the next failure.
            if (!CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)))
                Assert.Fail($"the client should predict a powered bay locking on; it saw {DescribeClientState(mobUid, podBayUid)}");
        });
    }

    private string DescribeClientState(EntityUid mobUid, EntityUid podBayUid)
    {
        var clientBayUid = ToClientUid(podBayUid);
        var clientMobUid = ToClientUid(mobUid);
        var transformSystem = CEntMan.System<SharedTransformSystem>();
        var popups = string.Join(" | ", CEntMan.System<PopupSystem>().WorldLabels.Select(label => label.Text));
        var doAfters = CComp<DoAfterComponent>(clientMobUid).DoAfters.Values.Select(doAfter => $"cancelled={doAfter.Cancelled} completed={doAfter.Completed}");
        return $"powered={CEntMan.System<SharedPowerReceiverSystem>().IsPowered(clientBayUid)}, live={CComp<KsExtractionPointComponent>(clientBayUid).Live}, " +
               $"mob at {transformSystem.GetMapCoordinates(clientMobUid)}, bay at {transformSystem.GetMapCoordinates(clientBayUid)}, " +
               $"do-afters [{string.Join(", ", doAfters)}], popups [{popups}], tick {CGameTiming.CurTick}, last server tick {CGameTiming.LastRealTick}";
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
