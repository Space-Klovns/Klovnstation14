#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The deploy pad and extraction beacon as a connected player's client sees them: the raid state each decides by is
///         the server's on the client too, through a raid opening and closing, so the client predicts a refusal
///         (starting nothing, and the server moves nobody) and a start (the do-after begins before the server hears of
///         it). Mechanism test, on the test rule, pad and beacon; the body is a real human, as it is what a player
///         drives.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidDeployPadSystem))]
public sealed class KsRaidDeployPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _pad = KsRaidTestPrototypes.Ids.PadId;

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Client ticks run after a click while the server stands still: the client handles its input on a tick, and
    ///         what it shows by then is its own prediction.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    [Test]
    public async Task ClientKnowsWhatThePadAndBeaconKnow()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var testMap = await Pair.CreateTestMap();
        EntityUid padUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnAtPosition(ReturnPointPrototype, testMap.GridCoords);
            padUid = SEntMan.SpawnAtPosition(_pad, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        await Pair.RunTicksSync(10);
        var deploySeconds = (float) SComp<KsRaidDeployPadComponent>(padUid).DeployDelay.TotalSeconds;

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await Pair.RunTicksSync(3);
        Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Generating), "precondition: the raid is being made");
        await AssertPadMatches(padUid, KsRaidPadState.Preparing, "while the raid is made");

        // Refused through the client: it starts nothing there, and the server moves nobody.
        await ClientActivate(padUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.False, "the client should predict the refusal and start nothing");
        });

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, deploySeconds * 2f + 1f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<DoAfterComponent>(mobUid).DoAfters, Is.Empty, "the server should start nothing for a refused use");
            Assert.That(SComp<TransformComponent>(mobUid).MapUid, Is.EqualTo(testMap.MapUid), "a refused use should move nobody");
            Assert.That(probe.Records.Any(record => record.Kind == KsRaidEventKind.Deployed), Is.False, "a refused use should deploy nobody");
        });

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        await Pair.RunTicksSync(3);
        await AssertPadMatches(padUid, KsRaidPadState.Open, "while the raid is open");

        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        var beaconUid = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
        await AssertBeaconMatches(beaconUid, true, "while the raid is open");

        // Accepted through the client: the do-after starts there before the server hears of it.
        await ClientActivate(padUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.True, "the client should predict the pad starting");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(mobUid), Is.False, "precondition: the server has not ticked since the click, so what the client shows is its own");
        });

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, 5f);
        await Pair.RunTicksSync(3);
        await AssertPadMatches(padUid, KsRaidPadState.Closing, "while the raid closes");
        await AssertBeaconMatches(beaconUid, false, "while the raid closes");

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished, (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        await Pair.RunTicksSync(3);
        await AssertPadMatches(padUid, KsRaidPadState.Offline, "after the last raid");
    }

    /// <summary>
    ///     A refusal only the server can know (the beacon accepted the use, but there is nowhere to return to) plays
    ///         its sound to the refused user alone, not to everyone near.
    /// </summary>
    [Test]
    public async Task ServerOnlyRefusalSoundsForTheUserAlone()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        var beaconUid = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
        var beacon = SComp<KsExtractionPointComponent>(beaconUid);
        var refusePath = ((SoundPathSpecifier) beacon.RefuseSound!).Path.ToString();

        await Server.WaitPost(() =>
        {
            // Nowhere to return to: no return point, and no pad off the raid map to fall back on.
            var returnQuery = SEntMan.AllEntityQueryEnumerator<KsRaidReturnPointComponent>();
            while (returnQuery.MoveNext(out var returnUid, out _))
                SEntMan.QueueDeleteEntity(returnUid);

            var padQuery = SEntMan.AllEntityQueryEnumerator<KsRaidDeployPadComponent>();
            while (padQuery.MoveNext(out var padUid, out _))
                SEntMan.QueueDeleteEntity(padUid);

            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, SComp<TransformComponent>(beaconUid).Coordinates);
        });

        await Pair.RunTicksSync(1);
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(mobUid, beaconUid), Is.True, "the beacon should take the use");
        });

        AudioComponent? refusal = null;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) beacon.ExtractDelay.TotalSeconds * 2f + 2f);
        for (var tick = 0; tick < capTicks && refusal == null; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
            {
                var audioQuery = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
                while (audioQuery.MoveNext(out var audio))
                {
                    if (audio.FileName == refusePath)
                        refusal = audio;
                }
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(mobUid).MapUid, Is.EqualTo(raidMapUid), "precondition: with nowhere to return to, the mob stays");
            Assert.That(refusal, Is.Not.Null, "the server should play the refusal sound");
            // Null for a sound everyone near hears.
            var listenerUids = refusal!.IncludedEntities ?? new HashSet<EntityUid>();
            Assert.That(listenerUids, Is.EquivalentTo(new[] { mobUid }), "the refusal sound should be for the refused user alone");
        });
    }

    /// <summary>
    ///     The pad's state on the server is <paramref name="expected"/>, and the client's copy is the same.
    /// </summary>
    private async Task AssertPadMatches(EntityUid padUid, KsRaidPadState expected, string when)
    {
        KsRaidPadState serverState = default;
        TimeSpan? serverEnd = null;
        await Server.WaitAssertion(() =>
        {
            var pad = SComp<KsRaidDeployPadComponent>(padUid);
            serverState = pad.State;
            serverEnd = pad.StateEnd;
            Assert.That(serverState, Is.EqualTo(expected), $"the server's pad should be {expected} {when}");
        });

        await Client.WaitAssertion(() =>
        {
            var pad = CComp<KsRaidDeployPadComponent>(ToClientUid(padUid));
            Assert.That(pad.State, Is.EqualTo(serverState), $"the client's pad should be {serverState}, as the server's, {when}");
            Assert.That(pad.StateEnd, Is.EqualTo(serverEnd), $"the client's pad should count down to the server's time {when}");
        });
    }

    private async Task AssertBeaconMatches(EntityUid beaconUid, bool expected, string when)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsExtractionPointComponent>(beaconUid).Live, Is.EqualTo(expected), $"the server's beacon should be live: {expected}, {when}");
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsExtractionPointComponent>(ToClientUid(beaconUid)).Live, Is.EqualTo(expected), $"the client's beacon should be live: {expected}, as the server's, {when}");
        });
    }

    /// <summary>
    ///     A use of <paramref name="targetUid"/> by the player, through the client's input system as a click goes.
    /// </summary>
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
