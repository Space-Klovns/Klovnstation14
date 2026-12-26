#nullable enable
using System;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.GameTicking;
using Content.Server.Polymorph.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph;
using NUnit.Framework;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ClientGhostRespawnSystem = Content.Client._KS14.GhostRespawn.GhostRespawnSystem;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.GhostRespawn;

/// <summary>
///     What ghost respawning remembers about a player belongs to the player, not their connection: a dropped one neither
///         loses it nor counts as a death.
/// </summary>
/// <remarks>
///     A real round (no dummy ticker), as reconnecting writes the player to it.
/// </remarks>
[TestFixture]
[TestOf(typeof(ServerGhostRespawnSystem))]
public sealed class KsGhostRespawnReconnectTest : GameTest
{
    public override PoolSettings PoolSettings => new() { DummyTicker = false, Connected = true, Dirty = true };

    // Long enough that a respawn never becomes allowed during a test.
    private const float CooldownSeconds = 300f;
    private const float PenaltySeconds = 5f;

    private readonly EntProtoId _mob = "KsGhostRespawnReconnectTestMob";
    private readonly EntProtoId _brain = "KsGhostRespawnReconnectTestBrain";
    private readonly ProtoId<PolymorphPrototype> _polymorph = "KsGhostRespawnReconnectTestPolymorph";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGhostRespawnReconnectTestMob
  components:
  - type: MindContainer
  - type: MobState

- type: entity
  id: KsGhostRespawnReconnectTestBrain
  components:
  - type: MindContainer
  - type: Brain

- type: polymorph
  id: KsGhostRespawnReconnectTestPolymorph
  configuration:
    entity: KsGhostRespawnReconnectTestMob
    forced: true
    revertOnDeath: true
    revertOnDelete: true
";

    public enum Loss
    {
        Death,
        Deletion,
        Gibbing,
    }

    private ServerGhostRespawnSystem ServerRespawn => SEntMan.System<ServerGhostRespawnSystem>();

    /// <summary>
    ///     Puts the player's mind in a new, living mob.
    /// </summary>
    private async Task<EntityUid> SpawnPlayerBodyAsync()
    {
        EntityUid bodyUid = default;
        await Server.WaitPost(() =>
        {
            bodyUid = SEntMan.SpawnEntity(_mob, MapCoordinates.Nullspace);
            SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Alive);
            MoveMindTo(bodyUid, ServerSession!.UserId);
        });
        await Pair.RunTicksSync(3);

        return bodyUid;
    }

    private void MoveMindTo(EntityUid uid, NetUserId userId)
    {
        var mindSystem = SEntMan.System<SharedMindSystem>();
        var mindUid = mindSystem.GetMind(userId) ?? mindSystem.CreateMind(userId).Owner;
        mindSystem.TransferTo(mindUid, uid);
    }

    private async Task SetMobStateAsync(EntityUid uid, MobState state)
    {
        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(uid, state));
        await Pair.RunTicksSync(3);
    }

    private async Task ReconnectAsync()
    {
        await ConnectAsync(await DisconnectAsync());
    }

    /// <returns>The session that ended.</returns>
    private async Task<ICommonSession> DisconnectAsync()
    {
        var session = ServerSession!;
        var clientNetManager = Client.ResolveDependency<IClientNetManager>();

        await Client.WaitPost(() => clientNetManager.ClientDisconnect("testing"));
        await Pair.RunTicksSync(5);
        Assert.That(session.Status, Is.EqualTo(SessionStatus.Disconnected), "precondition: the player left");
        return session;
    }

    private async Task ConnectAsync(ICommonSession session)
    {
        var clientNetManager = Client.ResolveDependency<IClientNetManager>();

        await Task.WhenAll(Client.WaitIdleAsync(), Server.WaitIdleAsync());
        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => clientNetManager.ClientConnect(null!, 0, session.Name));
        await Pair.RunTicksSync(10);

        Assert.That(ServerSession?.Status, Is.EqualTo(SessionStatus.InGame), "precondition: the player is back");
        Assert.That(ServerSession, Is.Not.SameAs(session), "precondition: on a session of its own");
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task AGhostKeepsItsTimerThroughAReconnect()
    {
        var bodyUid = await SpawnPlayerBodyAsync();
        await SetMobStateAsync(bodyUid, MobState.Dead);

        // A ghost that can't return: it goes with the connection, and nothing puts its player back in the body.
        await Server.WaitPost(() => MoveMindTo(SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace), ServerSession!.UserId));
        await Pair.RunTicksSync(3);

        TimeSpan? respawnTime = null;
        await Server.WaitPost(() => respawnTime = ServerRespawn.GetRespawnTime(ServerSession!));
        Assert.That(respawnTime, Is.Not.Null, "precondition: dying started the timer");

        await ReconnectAsync();

        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.EqualTo(respawnTime),
            "reconnecting lost or moved the ghost's respawn timer"));
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientGhostRespawnSystem>().LocalRespawnTime, Is.EqualTo(respawnTime),
            "the client wasn't told its respawn time again"));

        // The body it is for is still theirs.
        await SetMobStateAsync(bodyUid, MobState.Alive);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False,
            "reviving the body after a reconnect didn't cancel the timer"));
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnPenaltySeconds), PenaltySeconds)]
    public async Task ReconnectingDoesNotClearTheRespawnPenalty()
    {
        var bodyUid = await SpawnPlayerBodyAsync();
        await SetMobStateAsync(bodyUid, MobState.Dead);
        await Client.WaitPost(() => CEntMan.System<ClientGhostRespawnSystem>().RequestRespawn());
        await Pair.RunTicksSync(3);

        var penalty = TimeSpan.FromSeconds(PenaltySeconds);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetPenalty(ServerSession!), Is.EqualTo(penalty), "precondition: the respawn was charged"));

        await ReconnectAsync();

        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetPenalty(ServerSession!), Is.EqualTo(penalty), "reconnecting cleared the respawn penalty"));
    }

    /// <summary>
    ///     With the timer set to start on any ghosting: dropping out of a living body is none. Else the timer would run
    ///         on through the rest of that life, and be up when it ends.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ALivingPlayersDisconnectStartsNoTimer()
    {
        var bodyUid = await SpawnPlayerBodyAsync();

        // Only now, or leaving whatever body the round gave them would start it.
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnAlwaysStartTimer, true);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsSessionPendingRespawn(ServerSession!), Is.False, "precondition: alive, no timer"));

        await ReconnectAsync();

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(bodyUid), "precondition: back in the living body");
            Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.Null, "a living player's disconnect started a respawn timer");
        });

        // Control: really ghosting out of it does start one.
        await Server.WaitPost(() => MoveMindTo(SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace), ServerSession!.UserId));
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.Not.Null, "control: ghosting starts the timer"));
    }

    /// <summary>
    ///     Losing the living body while disconnected starts the timer there and then, however it goes. Without that, who
    ///         comes back as a ghost could never respawn.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ABodyLostWhileDisconnectedStartsTheTimer([Values] Loss loss)
    {
        var bodyUid = await SpawnPlayerBodyAsync();
        var session = await DisconnectAsync();
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(session), Is.Null, "precondition: leaving started nothing"));

        TimeSpan lostTime = default;
        await Server.WaitPost(() =>
        {
            lostTime = Server.Timing.CurTime;
            LoseBody(bodyUid, session.UserId, loss);
        });
        await Server.WaitRunTicks(3);

        TimeSpan? respawnTime = null;
        await Server.WaitPost(() => respawnTime = ServerRespawn.GetRespawnTime(session));
        Assert.That(respawnTime, Is.EqualTo(lostTime + TimeSpan.FromSeconds(CooldownSeconds)), "losing the body didn't start the timer then");

        await ConnectAsync(session);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientGhostRespawnSystem>().LocalRespawnTime, Is.EqualTo(respawnTime),
            "the returning player wasn't told their respawn time"));
    }

    /// <summary>
    ///     The same while they are coming back: they have a session by then, but aren't in the body yet.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ABodyLostWhileReconnectingStartsTheTimer()
    {
        var bodyUid = await SpawnPlayerBodyAsync();
        var session = await DisconnectAsync();

        TimeSpan? lostTime = null;
        void OnStatusChanged(object? sender, SessionStatusEventArgs args)
        {
            if (args.NewStatus != SessionStatus.Connected)
                return;

            lostTime = Server.Timing.CurTime;
            SEntMan.DeleteEntity(bodyUid);
        }

        await Server.WaitPost(() => Server.PlayerMan.PlayerStatusChanged += OnStatusChanged);
        await ConnectAsync(session);
        await Server.WaitPost(() => Server.PlayerMan.PlayerStatusChanged -= OnStatusChanged);
        Assert.That(lostTime, Is.Not.Null, "precondition: the body went before they were in the game");

        var respawnTime = lostTime + TimeSpan.FromSeconds(CooldownSeconds);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.EqualTo(respawnTime),
            "losing the body didn't start the timer then"));
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientGhostRespawnSystem>().LocalRespawnTime, Is.EqualTo(respawnTime),
            "the returning player wasn't told their respawn time"));
    }

    /// <summary>
    ///     A form whose death gives its player their own body back is no death of theirs, unless that body is dead.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ARevertedFormsDeathIsOnlyTheirsIfTheirBodyIsDead([Values] bool connected, [Values] bool originalAlive)
    {
        var testMap = await Pair.CreateTestMap();
        var bodyUid = await SpawnPlayerBodyAsync();
        EntityUid formUid = default;
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(bodyUid, testMap.GridCoords);
            var polymorphedUid = SEntMan.System<PolymorphSystem>().PolymorphEntity(bodyUid, _polymorph);
            Assert.That(polymorphedUid, Is.Not.Null, "precondition: polymorphed");
            formUid = polymorphedUid!.Value;
        });

        var session = ServerSession!;
        if (!connected)
            await DisconnectAsync();

        await Server.WaitPost(() =>
        {
            if (!originalAlive)
                SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Dead);

            Assert.That(ServerRespawn.GetRespawnTime(session), Is.Null, "precondition: no timer yet");
            LoseBody(formUid, session.UserId, Loss.Death);
        });
        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedMindSystem>().TryGetMind(session.UserId, out _, out var mindComponent), "precondition: has a mind");
            Assert.That(mindComponent!.OwnedEntity, Is.EqualTo(bodyUid), "precondition: they have their own body back");
            Assert.That(ServerRespawn.GetRespawnTime(session), originalAlive ? Is.Null : Is.Not.Null);

            // The body they are back in is followed again.
            SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, originalAlive ? MobState.Dead : MobState.Alive);
            Assert.That(ServerRespawn.GetRespawnTime(session), originalAlive ? Is.Not.Null : Is.Null, "their own body's state doesn't count");
        });

        if (!connected)
            await ConnectAsync(session);
    }

    /// <summary>
    ///     Only the last body counts: one they had before it, recovering from critical, doesn't undo the death that
    ///         started the timer.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task AnEarlierBodysRecoveryKeepsTheTimer()
    {
        var oldBodyUid = await SpawnPlayerBodyAsync();
        await SetMobStateAsync(oldBodyUid, MobState.Critical);
        var newBodyUid = await SpawnPlayerBodyAsync();
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.IsEntityTrackingThisSessionsDeath(oldBodyUid, ServerSession!),
            "precondition: the body they left is followed"));

        await SetMobStateAsync(newBodyUid, MobState.Dead);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.Not.Null, "precondition: dying started the timer"));

        await SetMobStateAsync(oldBodyUid, MobState.Alive);
        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(ServerSession!), Is.Not.Null,
            "a body they had before stopped the timer of their death"));
    }

    private void LoseBody(EntityUid bodyUid, NetUserId userId, Loss loss)
    {
        switch (loss)
        {
            case Loss.Death:
                // Through critical, which is no death and mustn't stop the body from being followed.
                SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Critical);
                SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Dead);
                break;
            case Loss.Gibbing:
                MoveMindTo(SEntMan.SpawnEntity(_brain, MapCoordinates.Nullspace), userId);
                SEntMan.DeleteEntity(bodyUid);
                break;
            default:
                SEntMan.DeleteEntity(bodyUid);
                break;
        }
    }

    /// <summary>
    ///     A body whose player's mind was moved to another while they were away is no longer their life.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ABodyNoLongerTheirsStartsNoTimer()
    {
        var deadBodyUid = await SpawnPlayerBodyAsync();
        var session = await DisconnectAsync();

        await Server.WaitPost(() =>
        {
            var newBodyUid = SEntMan.SpawnEntity(_mob, MapCoordinates.Nullspace);
            SEntMan.System<MobStateSystem>().ChangeMobState(newBodyUid, MobState.Alive);
            MoveMindTo(newBodyUid, session.UserId);
            SEntMan.System<MobStateSystem>().ChangeMobState(deadBodyUid, MobState.Dead);
            SEntMan.DeleteEntity(deadBodyUid);
        });

        await Server.WaitAssertion(() => Assert.That(ServerRespawn.GetRespawnTime(session), Is.Null,
            "the end of a body they no longer have started the timer"));
        await ConnectAsync(session);
    }

    /// <summary>
    ///     The other body is: losing it starts the timer, though they were never in it.
    /// </summary>
    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), CooldownSeconds)]
    public async Task ABodyGivenWhileDisconnectedStartsTheTimerWhenLost([Values] Loss loss)
    {
        await SpawnPlayerBodyAsync();
        var session = await DisconnectAsync();

        await Server.WaitAssertion(() =>
        {
            var newBodyUid = SEntMan.SpawnEntity(_mob, MapCoordinates.Nullspace);
            SEntMan.System<MobStateSystem>().ChangeMobState(newBodyUid, MobState.Alive);
            MoveMindTo(newBodyUid, session.UserId);
            Assert.That(ServerRespawn.GetRespawnTime(session), Is.Null, "being given a living body started the timer");

            LoseBody(newBodyUid, session.UserId, loss);
            Assert.That(ServerRespawn.GetRespawnTime(session), Is.EqualTo(Server.Timing.CurTime + TimeSpan.FromSeconds(CooldownSeconds)),
                "losing the body they were given didn't start the timer");
        });
        await ConnectAsync(session);
    }
}
