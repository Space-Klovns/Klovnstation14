#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using System.Linq;
using Content.Server.Mind;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.CCVar;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The extraction round as a player meets it: the preset, its map and its job. A content test: it needs the private
///         module's data, and is skipped without it.
/// </summary>
[TestFixture]
public sealed class KsExtractionRoundFlowTest : GameTest
{
    // Destructive: forcing the preset stays with the pair through its recycling, and every round after would start the
    //      extraction rule.
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, InLobby = true, Dirty = true, Destructive = true };

    private readonly ProtoId<GameMapPrototype> _hubMap = "KsExtractionHub";
    private readonly ProtoId<GamePresetPrototype> _preset = "KsExtraction";
    private readonly ProtoId<JobPrototype> _job = "KsContractor";
    private readonly ProtoId<NpcFactionPrototype> _faction = "KsContractor";

    [Test]
    public async Task PlayerSpawnsOnHub()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        var ticker = Server.System<GameTicker>();
        await OverrideCVar(Side.Server, CCVars.GameMap, _hubMap.Id);

        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
        ticker.ToggleReadyAll(true);
        await Pair.WaitCommand($"forcepreset {_preset.Id}");
        await Pair.RunTicksSync(10);

        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should have started");

        await Server.WaitAssertion(() =>
        {
            var body = ServerSession!.AttachedEntity;
            Assert.That(SEntMan.EntityExists(body), Is.True, "the player should have a body");

            var station = Server.System<StationSystem>();
            Assert.That(station.GetOwningStation(body!.Value), Is.Not.Null, "the body should be on the hub station");

            var mind = Server.System<MindSystem>().GetMind(body.Value);
            Assert.That(Server.System<SharedJobSystem>().MindTryGetJobId(mind, out var job), Is.True);
            Assert.That(job, Is.EqualTo(_job), "the player should be a contractor");

            Assert.That(SEntMan.GetComponent<NpcFactionMemberComponent>(body.Value).Factions, Is.EquivalentTo(new[] { _faction }),
                "contractors fight as their own faction");
            Assert.That(SEntMan.GetComponent<KsRaidBodyComponent>(body.Value).UserId, Is.EqualTo(ServerSession.UserId),
                "the body is the player's own");
        });
    }

    /// <summary>
    ///     The lobby lists jobs by department, so a job in none can't be picked ("no job slots"): every job the hub offers
    ///         is in one, and a late join as the contractor spawns the player on the hub. The round loaded the hub as its own
    ///         station (its map pool), not through a rule's <see cref="KsExtractionRuleComponent.HubMap"/>, and its map
    ///         must still be marked a hub, or nobody there is pacified.
    /// </summary>
    [Test]
    public async Task LateJoinSpawnsContractorOnHub()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        var ticker = Server.System<GameTicker>();
        await OverrideCVar(Side.Server, CCVars.GameMap, _hubMap.Id);

        // Not ready, so the round starts without them and they join late, as from the lobby's menu.
        await Pair.WaitCommand($"forcepreset {_preset.Id}");
        await Pair.RunTicksSync(10);
        if (ticker.RunLevel != GameRunLevel.InRound)
            await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(10);
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should have started");

        await Server.WaitAssertion(() =>
        {
            var stationSystem = Server.System<StationSystem>();
            var stationJobs = Server.System<StationJobsSystem>();
            var stations = stationSystem.GetStations();
            Assert.That(stations, Is.Not.Empty, "the hub should be a station");

            var departmentJobs = SProtoMan.EnumeratePrototypes<DepartmentPrototype>().SelectMany(department => department.Roles).ToHashSet();
            foreach (var station in stations)
            {
                foreach (var (jobId, slots) in stationJobs.GetJobs(station))
                {
                    if (slots is 0)
                        continue;

                    Assert.That(departmentJobs, Does.Contain(jobId), $"the hub offers {jobId}, which is in no department, so the lobby can't list it");
                }
            }

            ticker.MakeJoinGame(ServerSession!, stations[0], _job);

            var body = ServerSession!.AttachedEntity;
            Assert.That(SEntMan.EntityExists(body), Is.True, "the late join gave the player no body");
            Assert.That(stationSystem.GetOwningStation(body!.Value), Is.EqualTo((EntityUid?) stations[0]), "the body should be on the hub");
            Assert.That(SEntMan.HasComponent<KsExtractionHubStationComponent>(stations[0]), Is.True, "the round's station should be the hub");
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(body.Value), Is.True, "a player on the round's own hub should be pacified");
        });
    }
}
