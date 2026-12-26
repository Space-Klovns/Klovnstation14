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
///     Bodies for a player to have, lose and leave, and a connection to drop.
/// </summary>
/// <remarks>
///     A real round (no dummy ticker), as reconnecting writes the player to it.
///     Not dirty, as a new pair for each test would take minutes: each starts a round of its own instead.
/// </remarks>
public abstract class KsGhostRespawnTestBase : GameTest
{
    public override PoolSettings PoolSettings => new() { DummyTicker = false, Connected = true };

    // Long enough that a respawn never becomes allowed during a test.
    protected const float CooldownSeconds = 300f;
    protected const float PenaltySeconds = 5f;

    protected readonly EntProtoId Mob = "KsGhostRespawnBodyTestMob";
    protected readonly EntProtoId Brain = "KsGhostRespawnBodyTestBrain";
    protected readonly ProtoId<PolymorphPrototype> Polymorph = "KsGhostRespawnBodyTestPolymorph";
    protected readonly ProtoId<PolymorphPrototype> ObjectPolymorph = "KsGhostRespawnBodyTestObjectPolymorph";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGhostRespawnBodyTestMob
  components:
  - type: MindContainer
  - type: MobState

- type: entity
  id: KsGhostRespawnBodyTestBrain
  components:
  - type: MindContainer
  - type: Brain

- type: entity
  id: KsGhostRespawnBodyTestObject
  components:
  - type: MindContainer

- type: polymorph
  id: KsGhostRespawnBodyTestPolymorph
  configuration:
    entity: KsGhostRespawnBodyTestMob
    forced: true
    revertOnDeath: true
    revertOnDelete: true

- type: polymorph
  id: KsGhostRespawnBodyTestObjectPolymorph
  configuration:
    entity: KsGhostRespawnBodyTestObject
    forced: true
    revertOnDelete: false
";

    public enum Loss
    {
        Death,
        Deletion,
        Gibbing,
    }

    /// <summary>
    ///     The pool hands a pair of the same settings on as it is, with the last test's round, timers and all.
    /// </summary>
    [SetUp]
    public async Task StartRound()
    {
        await Server.WaitPost(() => SEntMan.System<GameTicker>().RestartRound());
        await Pair.RunTicksSync(5);
    }

    protected ServerGhostRespawnSystem ServerRespawn => SEntMan.System<ServerGhostRespawnSystem>();

    /// <summary>
    ///     Puts the player's mind in a new, living mob.
    /// </summary>
    protected async Task<EntityUid> SpawnPlayerBodyAsync()
    {
        EntityUid bodyUid = default;
        await Server.WaitPost(() =>
        {
            bodyUid = SEntMan.SpawnEntity(Mob, MapCoordinates.Nullspace);
            SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Alive);
            MoveMindTo(bodyUid, ServerSession!.UserId);
        });
        await Pair.RunTicksSync(3);

        return bodyUid;
    }

    protected void MoveMindTo(EntityUid uid, NetUserId userId)
    {
        var mindSystem = SEntMan.System<SharedMindSystem>();
        var mindUid = mindSystem.GetMind(userId) ?? mindSystem.CreateMind(userId).Owner;
        mindSystem.TransferTo(mindUid, uid);
    }

    protected async Task SetMobStateAsync(EntityUid uid, MobState state)
    {
        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(uid, state));
        await Pair.RunTicksSync(3);
    }

    protected async Task ReconnectAsync()
    {
        await ConnectAsync(await DisconnectAsync());
    }

    /// <returns>The session that ended.</returns>
    protected async Task<ICommonSession> DisconnectAsync()
    {
        var session = ServerSession!;
        var clientNetManager = Client.ResolveDependency<IClientNetManager>();

        await Client.WaitPost(() => clientNetManager.ClientDisconnect("testing"));
        await Pair.RunTicksSync(5);
        Assert.That(session.Status, Is.EqualTo(SessionStatus.Disconnected), "precondition: the player left");
        return session;
    }

    protected async Task ConnectAsync(ICommonSession session)
    {
        var clientNetManager = Client.ResolveDependency<IClientNetManager>();

        await Task.WhenAll(Client.WaitIdleAsync(), Server.WaitIdleAsync());
        Client.SetConnectTarget(Server);
        await Client.WaitPost(() => clientNetManager.ClientConnect(null!, 0, session.Name));
        await Pair.RunTicksSync(10);

        Assert.That(ServerSession?.Status, Is.EqualTo(SessionStatus.InGame), "precondition: the player is back");
        Assert.That(ServerSession, Is.Not.SameAs(session), "precondition: on a session of its own");
    }

    protected void LoseBody(EntityUid bodyUid, NetUserId userId, Loss loss)
    {
        switch (loss)
        {
            case Loss.Death:
                // Through critical, which is no death and mustn't stop the body from being followed.
                SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Critical);
                SEntMan.System<MobStateSystem>().ChangeMobState(bodyUid, MobState.Dead);
                break;
            case Loss.Gibbing:
                MoveMindTo(SEntMan.SpawnEntity(Brain, MapCoordinates.Nullspace), userId);
                SEntMan.DeleteEntity(bodyUid);
                break;
            default:
                SEntMan.DeleteEntity(bodyUid);
                break;
        }
    }
}
