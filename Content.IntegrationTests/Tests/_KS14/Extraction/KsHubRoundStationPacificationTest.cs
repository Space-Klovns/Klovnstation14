#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Shared.CCVar;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The extraction preset loads the hub as the round's own station (its map pool), not through a rule's
///         <see cref="KsExtractionRuleComponent.HubMap"/>. Its map must still be marked a hub, or nobody there is pacified.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsHubRoundStationPacificationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, InLobby = true, Dirty = true };

    private readonly ProtoId<GameMapPrototype> _hubMap = "KsExtractionHub";
    private readonly ProtoId<JobPrototype> _job = "KsContractor";

    [Test]
    public async Task PlayerSpawnedOnTheRoundsHubIsPacified()
    {
        if (!SProtoMan.HasIndex(_hubMap))
            Assert.Ignore("The extraction hub lives in the private module, and it is not there.");

        await OverrideCVar(Side.Server, CCVars.GameMap, _hubMap.Id);

        var ticker = Server.System<GameTicker>();
        await Server.WaitPost(() => ticker.StartRound());
        await Pair.RunTicksSync(10);
        Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should have started");

        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<KsExtractionHubStationComponent>();
            Assert.That(query.MoveNext(out var stationUid, out _), Is.True, "the round's station should be the hub");

            ticker.MakeJoinGame(ServerSession!, stationUid, _job);
            var mobUid = ServerSession!.AttachedEntity ?? default;
            Assert.That(SEntMan.EntityExists(mobUid), Is.True, "the join gave the player no body");
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(mobUid), Is.True, "a player on the hub should be pacified");
        });
    }
}
