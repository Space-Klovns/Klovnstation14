#nullable enable
using System;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Server.GameTicking;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ClientGhostRespawnSystem = Content.Client._KS14.GhostRespawn.GhostRespawnSystem;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.Minigames.TemporaryBody;

/// <summary>
///     Lending a ghost's mind a body and giving the ghost back exactly as it was, whatever ends the visit, without
///         touching the player's respawn timer.
/// </summary>
[TestFixture]
[TestOf(typeof(KsTemporaryBodySystem))]
public sealed class KsTemporaryBodyTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Long enough that no timer started by a test runs out during it.
    private const float LongCooldownSeconds = 300f;

    private readonly EntProtoId _mob = "KsTemporaryBodyTestMob";
    private readonly EntProtoId _observer = GameTicker.ObserverPrototypeName;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTemporaryBodyTestMob
  components:
  - type: MindContainer
  - type: MobState
";

    private MindSystem Minds => SEntMan.System<MindSystem>();
    private KsTemporaryBodySystem Bodies => SEntMan.System<KsTemporaryBodySystem>();
    private ServerGhostRespawnSystem ServerRespawn => SEntMan.System<ServerGhostRespawnSystem>();

    private sealed record GhostSetup(EntityUid Mind, EntityUid Ghost, EntityUid? Body, EntityCoordinates GhostCoordinates);

    /// <summary>
    ///     The player is a ghost that is the mind's own entity: an observer, or someone whose body is gone.
    /// </summary>
    private async Task<GhostSetup> OwnedGhostAsync(TestMapData map)
    {
        GhostSetup setup = null!;
        await Server.WaitPost(() =>
        {
            var mindUid = Minds.CreateMind(ServerSession!.UserId).Owner;
            var ghostUid = SEntMan.SpawnAtPosition(_observer, map.GridCoords.Offset(new System.Numerics.Vector2(1.5f, 0.5f)));
            Minds.TransferTo(mindUid, ghostUid);
            setup = new GhostSetup(mindUid, ghostUid, null, SEntMan.GetComponent<TransformComponent>(ghostUid).Coordinates);
        });

        await Pair.RunTicksSync(3);
        return setup;
    }

    /// <summary>
    ///     The player died in a body and is a ghost visiting from it.
    /// </summary>
    private async Task<GhostSetup> VisitingGhostAsync(TestMapData map, bool canReturn)
    {
        EntityUid mindUid = default;
        EntityUid bodyUid = default;
        await Server.WaitPost(() =>
        {
            mindUid = Minds.CreateMind(ServerSession!.UserId).Owner;
            bodyUid = SEntMan.SpawnAtPosition(_mob, map.GridCoords);
            SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Alive);
            Minds.TransferTo(mindUid, bodyUid);
        });
        await Pair.RunTicksSync(3);

        await SetMobStateAsync(bodyUid, MobState.Dead);

        GhostSetup setup = null!;
        await Server.WaitPost(() =>
        {
            var ghostUid = SEntMan.System<GhostSystem>().SpawnGhost((mindUid, null), bodyUid, canReturn: true)!.Value;
            SEntMan.System<GhostSystem>().SetCanReturnToBody(new Entity<GhostComponent?>(ghostUid, null), canReturn);
            setup = new GhostSetup(mindUid, ghostUid, bodyUid, SEntMan.GetComponent<TransformComponent>(ghostUid).Coordinates);
        });

        await Pair.RunTicksSync(3);
        return setup;
    }

    /// <summary>
    ///     A fresh living mob on the map, and the player's mind put into it.
    /// </summary>
    private async Task<EntityUid> EnterCloneAsync(GhostSetup setup, TestMapData map)
    {
        EntityUid cloneUid = default;
        await Server.WaitPost(() =>
        {
            cloneUid = SEntMan.SpawnAtPosition(_mob, map.GridCoords.Offset(new System.Numerics.Vector2(3.5f, 0.5f)));
            SEntMan.System<MobStateSystem>().ChangeMobState(cloneUid, MobState.Alive);
            Assert.That(Bodies.Enter(ServerSession!, cloneUid), Is.True, "the ghost enters the clone");
        });

        await Pair.RunTicksSync(3);
        return cloneUid;
    }

    private async Task SetMobStateAsync(EntityUid uid, MobState state)
    {
        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(uid, state));
        await Pair.RunTicksSync(3);
    }

    private async Task ReleaseAsync(EntityUid cloneUid, bool deleteBody)
    {
        await Server.WaitPost(() => Assert.That(
            Bodies.Release(cloneUid, KsTemporaryBodyReleaseReason.Requested, deleteBody), Is.True, "released"));
        await Pair.RunTicksSync(3);
    }

    /// <summary>
    ///     The player is back in <paramref name="setup"/>'s ghost, where it was, with the mind as it was.
    /// </summary>
    private void AssertGhostRestored(GhostSetup setup, string state)
    {
        Assert.That(SEntMan.Deleted(setup.Ghost), Is.False, $"{state}: the ghost was kept");

        var mind = SEntMan.GetComponent<MindComponent>(setup.Mind);
        var ghostCoordinates = SEntMan.GetComponent<TransformComponent>(setup.Ghost).Coordinates;
        Assert.Multiple(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(setup.Ghost), $"{state}: the player is back in the ghost");
            Assert.That(mind.OwnedEntity, Is.EqualTo(setup.Body ?? setup.Ghost), $"{state}: the mind owns what it owned");
            Assert.That(mind.VisitingEntity, Is.EqualTo(setup.Body == null ? null : setup.Ghost), $"{state}: the mind visits what it visited");
            Assert.That(ghostCoordinates.EntityId, Is.EqualTo(setup.GhostCoordinates.EntityId), $"{state}: the ghost is back on its parent");
            Assert.That(ghostCoordinates.Position, Is.EqualTo(setup.GhostCoordinates.Position), $"{state}: the ghost is back where it was");
            Assert.That(SEntMan.HasComponent<KsParkedGhostComponent>(setup.Ghost), Is.False, $"{state}: the ghost is no longer parked");
            Assert.That(SEntMan.HasComponent<KsTemporaryBodyVisitorComponent>(setup.Mind), Is.False, $"{state}: the mind has no temporary body");
        });
    }

    private void AssertInClone(GhostSetup setup, EntityUid cloneUid)
    {
        var mind = SEntMan.GetComponent<MindComponent>(setup.Mind);
        Assert.Multiple(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(cloneUid), "the player controls the clone");
            Assert.That(mind.VisitingEntity, Is.EqualTo(cloneUid), "the mind visits the clone");
            Assert.That(mind.OwnedEntity, Is.EqualTo(setup.Body ?? setup.Ghost), "the mind still owns what it owned");
            Assert.That(SEntMan.Deleted(setup.Ghost), Is.False, "the ghost is kept while parked");
            Assert.That(SEntMan.GetComponent<TransformComponent>(setup.Ghost).MapID, Is.EqualTo(MapId.Nullspace), "the parked ghost is in nullspace");
        });
    }

    [Test]
    public async Task EnterAndReleaseRestoreAnOwnedGhost()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitAssertion(() => AssertInClone(setup, cloneUid));

        await ReleaseAsync(cloneUid, deleteBody: true);

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(setup, "owned ghost");
            Assert.That(SEntMan.Deleted(cloneUid), Is.True, "the caller asked for the clone to go");
        });
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task EnterAndReleaseRestoreAVisitingGhost(bool canReturn)
    {
        var map = await Pair.CreateTestMap();
        var setup = await VisitingGhostAsync(map, canReturn);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitAssertion(() => AssertInClone(setup, cloneUid));

        await ReleaseAsync(cloneUid, deleteBody: false);

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(setup, "visiting ghost");
            Assert.That(SEntMan.GetComponent<GhostComponent>(setup.Ghost).CanReturnToBody, Is.EqualTo(canReturn), "the ghost may return to its body as before");
            Assert.That(SEntMan.Deleted(cloneUid), Is.False, "the caller asked for the clone to stay");
        });
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), LongCooldownSeconds)]
    public async Task DyingInATemporaryBodyStartsNoRespawnTimer()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);
        var cloneUid = await EnterCloneAsync(setup, map);

        await SetMobStateAsync(cloneUid, MobState.Dead);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "the clone's death is no death of the player's"));

        // The corpse stays, as a match leaves it until the end.
        await ReleaseAsync(cloneUid, deleteBody: false);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "nor is leaving the corpse");
            Assert.That(SEntMan.HasComponent<KsTemporaryBodyComponent>(cloneUid), Is.True, "the corpse stays a temporary body");
        });

        // Neither is it a revival of the player's.
        await SetMobStateAsync(cloneUid, MobState.Alive);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "still nothing pending"));
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), LongCooldownSeconds)]
    public async Task LeavingATemporaryBodyStartsNoRespawnTimer()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);

        // Leaving a living mob starts the timer with this cvar, so a living clone left is the case to cover.
        var cloneUid = await EnterCloneAsync(setup, map);
        await ReleaseAsync(cloneUid, deleteBody: true);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "leaving a living clone"));

        cloneUid = await EnterCloneAsync(setup, map);
        await Server.WaitPost(() => SEntMan.DeleteEntity(cloneUid));
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "losing the clone to deletion"));
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    public async Task RespawnIsRefusedInATemporaryBodyAndAPendingTimerSurvivesIt()
    {
        var map = await Pair.CreateTestMap();
        // Dying in the body starts the timer, already up with no cooldown.
        var setup = await VisitingGhostAsync(map, canReturn: true);

        TimeSpan respawnTime = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.Not.Null, "precondition: the body's death started a timer");
            respawnTime = ServerRespawn.GetRespawnTime(ServerSession!)!.Value;
        });

        var cloneUid = await EnterCloneAsync(setup, map);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientGhostRespawnSystem>().LocalGate, Is.Not.Null, "the client is told it can't respawn"));

        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new GhostRespawnActMessage()));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(cloneUid), "a respawn asked for from the clone is refused");
            Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.EqualTo(respawnTime), "and charges nothing");
        });

        await SetMobStateAsync(cloneUid, MobState.Dead);
        await ReleaseAsync(cloneUid, deleteBody: false);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.EqualTo(respawnTime), "the timer is as it was");
            Assert.That(ServerRespawn.GetGate(ServerSession!), Is.Null, "and nothing holds it back any more");
        });
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientGhostRespawnSystem>().LocalGate, Is.Null, "the client hears so"));
    }

    [Test]
    public async Task GhostingFromATemporaryBodyReturnsToTheParkedGhost()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitPost(() => Assert.That(
            SEntMan.System<GhostSystem>().OnGhostAttempt(setup.Mind, canReturnGlobal: true), Is.True, "ghosting succeeds"));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(setup, "ghosted");
            Assert.That(Bodies.GetVisitor(cloneUid), Is.Null, "the clone is released");
        });
    }

    [Test]
    public async Task DeletingTheBodyReturnsTheMind()
    {
        var map = await Pair.CreateTestMap();
        var setup = await VisitingGhostAsync(map, canReturn: true);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitPost(() => SEntMan.DeleteEntity(cloneUid));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => AssertGhostRestored(setup, "clone deleted"));
    }

    [Test]
    public async Task LosingTheOwnedBodyDuringTheVisitBarsTheReturn()
    {
        var map = await Pair.CreateTestMap();
        var setup = await VisitingGhostAsync(map, canReturn: true);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitPost(() => SEntMan.DeleteEntity(setup.Body!.Value));
        await Pair.RunTicksSync(3);
        await ReleaseAsync(cloneUid, deleteBody: true);

        // What upstream does to a visiting ghost whose body is deleted.
        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(setup with { Body = null }, "body lost");
            Assert.That(SEntMan.GetComponent<GhostComponent>(setup.Ghost).CanReturnToBody, Is.False, "there is no body to return to");
        });
    }

    [Test]
    public async Task UnvisitingFromOutsideUnparksTheGhost()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Server.WaitPost(() => Minds.UnVisit(setup.Mind));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(setup, "unvisited");
            Assert.That(Bodies.GetVisitor(cloneUid), Is.Null, "the clone is released");
        });
    }

    [Test]
    public async Task DisconnectingInATemporaryBodyReleasesIt()
    {
        var map = await Pair.CreateTestMap();
        var setup = await OwnedGhostAsync(map);
        var cloneUid = await EnterCloneAsync(setup, map);

        await Client.WaitPost(() => Client.ResolveDependency<IClientNetManager>().ClientDisconnect("test disconnect"));
        await Pair.RunTicksSync(5);

        // As upstream does with a ghost whose player leaves it: deleted, and the mind holds nothing until reconnect.
        await Server.WaitAssertion(() =>
        {
            var mind = SEntMan.GetComponent<MindComponent>(setup.Mind);
            Assert.That(Bodies.GetVisitor(cloneUid), Is.Null, "the clone is released");
            Assert.That(SEntMan.HasComponent<KsTemporaryBodyVisitorComponent>(setup.Mind), Is.False, "the mind has no temporary body");
            Assert.That(SEntMan.Deleted(setup.Ghost), Is.True, "the ghost left by its player is deleted");
            Assert.That(mind.VisitingEntity, Is.Null, "the mind visits nothing");
        });

        // The pair reconnects the client when it is recycled.
    }
}
