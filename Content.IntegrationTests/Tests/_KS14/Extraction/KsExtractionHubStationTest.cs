#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The hub as a second station beside a normal round: the rule loads it, and only the spawns at it are claimed.
///         The rule is a test prototype; the hub map and its job are the private module's, so it is skipped without it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsExtractionHubStationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, InLobby = true, Dirty = true };

    private readonly ProtoId<GameMapPrototype> _hubMap = "KsExtractionHub";
    private readonly ProtoId<JobPrototype> _job = "KsContractor";
    private readonly EntProtoId _hubRule = KsRaidTestPrototypes.Ids.EndlessHubRuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;

    [Test]
    public async Task HubLoadsAsAStationAndOnlyItsSpawnsAreClaimed()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        var ticker = Server.System<GameTicker>();
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(10);
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should have started");

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _hubRule);
        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(rule.HubMapUid, Is.Not.Null, "the rule should note the hub's map");
            Assert.That(rule.HubStationUid, Is.Not.Null, "the hub should be a station");

            var mapSystem = Server.System<SharedMapSystem>();
            Assert.That(mapSystem.IsInitialized(rule.HubMapUid!.Value), Is.True, "the hub should be initialised");
            Assert.That(mapSystem.IsPaused(rule.HubMapUid.Value), Is.False, "the hub should be running");

            Assert.That(Server.System<StationJobsSystem>().GetJobs(rule.HubStationUid!.Value).ContainsKey(_job), Is.True,
                "the hub should offer the contractor job");

            // The pooled round's own station, were there one, is not the hub: spawns there are the crew's.
            EntityUid mob = default;
            var crewMob = SEntMan.SpawnEntity(_mob, MapCoordinates.Nullspace);
            SEntMan.EventBus.RaiseEvent(EventSource.Local,
                new PlayerSpawnCompleteEvent(crewMob, ServerSession!, null, lateJoin: true, silent: true, 0, EntityUid.Invalid, new HumanoidCharacterProfile()));
            Assert.That(SEntMan.HasComponent<KsRaidBodyComponent>(crewMob), Is.False, "a spawn off the hub should not be claimed");

            ticker.MakeJoinGame(ServerSession!, rule.HubStationUid.Value, _job);
            mob = ServerSession!.AttachedEntity ?? default;
            Assert.That(SEntMan.EntityExists(mob), Is.True, "the late join gave the player no body");
            Assert.That(SEntMan.TryGetComponent(mob, out KsRaidBodyComponent? body), Is.True, "a spawn on the hub should be claimed");
            Assert.That(body!.UserId, Is.EqualTo(ServerSession.UserId));
        });
    }
}
